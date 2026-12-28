<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import PlanoSvg from '@/deposito/PlanoSvg.vue'
import { codigoEstanteria, type Documento } from '@/deposito/modelo'
import { tipoDe } from '@/deposito/mobiliario'
import { armarFrente, type Lugar } from '@/frente'
import { http } from '@/shared/api/httpClient'
import { verCantidad } from '@/stock'
import { paradasDelPedido, type DetallePedido, type Parada } from '@/pedidos'

/**
 * Dónde está cada producto del pedido, antes de tomarlo y mientras se arma: el depósito visto desde arriba con los muebles
 * resaltados y un punto numerado por producto en el orden sugerido; al lado, en grande, el código de la ubicación y en
 * palabras sector, pasillo, mueble y nivel, y cuántas sacar. Al tocar un producto se centra el mapa y aparece el frente del
 * mueble con el lugar marcado. Lo del local y lo sin ubicar se dicen sin mapa. No toma el foco: la pistola sigue en el campo
 * de lectura (cada toque avisa «reenfocar»). Usa PlanoSvg y armarFrente tal como están.
 */
const props = defineProps<{ pedido: DetallePedido }>()
const emit = defineEmits<{ reenfocar: [] }>()

const paradas = computed(() => paradasDelPedido(props.pedido))
const enDeposito = computed(() => paradas.value.filter(p => p.tipo === 'deposito'))
const elegida = ref<string | null>(null)
const actual = computed<Parada | undefined>(() => paradas.value.find(p => p.linea.id === elegida.value) ?? paradas.value[0])

// El plano se lee una vez por sesión de la página: es el mismo para todos los pedidos.
let pedidoPlano: Promise<Documento | null> | null = null
const leerPlano = () => (pedidoPlano ??= http.get('/deposito').then(({ data }) =>
  data.plano ? { plano: data.plano, sectores: data.sectores, estanterias: data.estanterias, zonas: data.zonas } as Documento : null)
  .catch(() => { pedidoPlano = null; return null }))
const documento = ref<Documento | null>(null)
onMounted(async () => { if (enDeposito.value.length) documento.value = await leerPlano() })
watch(() => enDeposito.value.length, async n => { if (n && !documento.value) documento.value = await leerPlano() })

const piezaDe = (p: Parada) => p.principal?.ubicacion.estanteriaId ?? p.principal?.ubicacion.zonaId ?? null
const conjunto = computed(() => [...new Set(enDeposito.value.map(piezaDe).filter((x): x is string => !!x))])
const seleccion = computed(() => (actual.value ? piezaDe(actual.value) : null))
const mueble = computed(() => documento.value?.estanterias.find(e => e.id === actual.value?.principal?.ubicacion.estanteriaId) ?? null)
const zona = computed(() => documento.value?.zonas.find(z => z.id === actual.value?.principal?.ubicacion.zonaId) ?? null)

// ——— Los puntos numerados, en una capa con el mismo viewBox que el plano ———

const marco = ref<HTMLElement | null>(null)
const plano = ref<InstanceType<typeof PlanoSvg> | null>(null)
const vista = ref('0 0 10 10')
const escala = ref(0.02)
let observador: MutationObserver | undefined
function seguirVista() {
  const svg = marco.value?.querySelector('svg.plano')
  if (!svg) return
  const leer = () => {
    vista.value = svg.getAttribute('viewBox') ?? vista.value
    const w = Number(vista.value.split(' ')[2]) || 10
    escala.value = w / Math.max(1, svg.clientWidth)
  }
  leer()
  observador?.disconnect()
  observador = new MutationObserver(leer)
  observador.observe(svg, { attributes: true, attributeFilter: ['viewBox'] })
}
watch(documento, async d => { if (d) { await nextTick(); seguirVista(); centrar() } })
onBeforeUnmount(() => observador?.disconnect())

/** Los puntos: uno por producto; si dos caen en el mismo mueble, se corren un poco para que se lean los dos números. */
const puntos = computed(() => {
  const vistos = new Map<string, number>()
  return enDeposito.value.filter(p => p.principal?.x != null && p.principal?.y != null).map(p => {
    const clave = `${p.principal!.x}|${p.principal!.y}`
    const n = vistos.get(clave) ?? 0
    vistos.set(clave, n + 1)
    return { parada: p, x: p.principal!.x! + n * escala.value * 26, y: p.principal!.y! }
  })
})

function centrar() {
  const u = actual.value?.principal
  if (u?.x != null && u?.y != null) plano.value?.mostrar({ x: u.x, y: u.y })
}

// ——— El frente del mueble, con el lugar marcado ———

const lugares = ref<Lugar[] | null>(null)
const frenteDe = ref<string | null>(null)
watch(() => mueble.value?.id, async id => {
  lugares.value = null
  frenteDe.value = id ?? null
  if (!id) return
  try {
    const { data } = await http.get<Lugar[]>('/stock/lugares', { params: { estanteriaId: id } })
    if (frenteDe.value === id) lugares.value = data
  } catch { /* es una ayuda: sin el frente quedan el código y las palabras */ }
}, { immediate: true })
const lugarActual = computed(() => lugares.value?.find(l => l.ubicacion.id === actual.value?.principal?.ubicacion.id) ?? null)
const secciones = computed(() => mueble.value && lugares.value
  ? armarFrente(mueble.value, lugares.value, lugarActual.value?.cara === 'B' ? 'B' : 'A') : [])
const filaActual = computed(() => secciones.value.flatMap(s => s.filas).find(f => f.celdas.some(c => c.lugar.ubicacion.id === lugarActual.value?.ubicacion.id)))
const celdaActual = computed(() => filaActual.value?.celdas.find(c => c.lugar.ubicacion.id === lugarActual.value?.ubicacion.id))

/** «Sector Calzado · Pasillo 1 · Rack 3 · Nivel 2 · Espacio 1», con lo que se sepa. */
const enPalabras = computed(() => {
  const u = actual.value?.principal?.ubicacion
  if (!u) return []
  const m = mueble.value
  const sector = documento.value?.sectores.find(s => s.id === (m?.sectorId ?? u.sectorId))
  const partes: string[] = []
  if (sector) partes.push(`Sector ${sector.nombre}`)
  if (m) {
    const tipo = tipoDe(m)
    partes.push(`Pasillo ${m.pasillo}`, `${tipo === 'Rack' ? 'Rack' : tipo === 'Cajones' ? 'Cajonera' : tipo === 'Modular' ? 'Modular' : 'Mueble'} ${m.numero} (${codigoEstanteria(m)})`)
    if (filaActual.value) partes.push(filaActual.value.titulo)
    if (celdaActual.value) partes.push(celdaActual.value.titulo)
    else if (!lugares.value) partes.push(u.descripcion.split(', ').slice(1).join(', '))
  } else if (zona.value) partes.push(u.descripcion)
  else partes.push(u.descripcion)
  return partes.filter(Boolean)
})

function elegir(p: Parada) {
  elegida.value = p.linea.id
  void nextTick(centrar)
  emit('reenfocar')
}
function tocarPieza(id: string | null) {
  const p = enDeposito.value.find(x => piezaDe(x) === id)
  if (p) elegir(p)
  else emit('reenfocar')
}

const nombre = (p: Parada) => [p.linea.sku ?? p.linea.nombre, p.linea.variante].filter(Boolean).join(' · ')
</script>

<template>
  <section v-if="paradas.length" class="minimapa" data-prueba="minimapa" aria-label="Dónde está cada producto">
    <ol class="productos" role="list">
      <li v-for="p in paradas" :key="p.linea.id">
        <button type="button" tabindex="-1" :class="{ elegida: actual?.linea.id === p.linea.id, [p.tipo]: true }" :data-sku="p.linea.sku ?? ''"
          data-prueba="parada" @mousedown.prevent @click="elegir(p)">
          <span class="numero" :class="p.tipo">{{ p.numero ?? (p.tipo === 'local' ? 'L' : '?') }}</span>
          <span class="texto"><b>{{ nombre(p) }}</b>
            <small>{{ p.tipo === 'deposito' ? p.principal!.ubicacion.codigo : p.tipo === 'local' ? 'En el local' : 'Sin ubicar' }} · sacá {{ verCantidad(p.sacar) }}</small>
          </span>
        </button>
      </li>
    </ol>

    <div v-if="actual" class="detalle" data-prueba="donde">
      <template v-if="actual.tipo === 'deposito'">
        <p class="codigo" data-prueba="donde-codigo">{{ actual.principal!.ubicacion.codigo }}</p>
        <p class="palabras" data-prueba="donde-palabras">{{ enPalabras.join(' · ') }}</p>
        <p class="sacar" data-prueba="donde-sacar">Sacá <b>{{ verCantidad(actual.sacar) }}</b> de {{ nombre(actual) }}</p>
        <p v-if="actual.otras.length" class="otras">También en {{ actual.otras.map(o => `${o.ubicacion.codigo} (${verCantidad(o.cantidad)})`).join(', ') }}</p>
        <p v-if="actual.tambienLocal" class="otras">También hay en el local.</p>
      </template>
      <p v-else-if="actual.tipo === 'local'" class="aviso-grande local" data-prueba="donde-local">
        Está en el LOCAL<small>Sacá {{ verCantidad(actual.sacar) }} de {{ nombre(actual) }} del local y tocá «Sale del local».</small>
      </p>
      <p v-else class="aviso-grande sin" data-prueba="donde-sin-ubicar">
        Sin ubicar<small>{{ nombre(actual) }} no tiene stock ubicado en el depósito.</small>
      </p>
    </div>

    <div v-if="enDeposito.length && documento" ref="marco" class="mapa" data-prueba="mapa">
      <PlanoSvg ref="plano" :documento="documento" :conjunto="conjunto" :seleccion="seleccion" @seleccionar="tocarPieza" />
      <svg class="capa" :viewBox="vista" aria-hidden="true">
        <g v-for="pt in puntos" :key="pt.parada.linea.id" :transform="`translate(${pt.x} ${pt.y})`" :class="{ actual: actual?.linea.id === pt.parada.linea.id }"
          data-prueba="punto" :data-numero="pt.parada.numero ?? ''">
          <circle :r="escala * 13" :stroke-width="escala * 2.5" />
          <text text-anchor="middle" dominant-baseline="central" :font-size="escala * 14">{{ pt.parada.numero }}</text>
        </g>
      </svg>
    </div>

    <div v-if="actual?.tipo === 'deposito' && secciones.length" class="frente" data-prueba="frente-pedido">
      <p class="titulo-frente">Frente de {{ mueble ? codigoEstanteria(mueble) : '' }}</p>
      <div v-for="(s, i) in secciones" :key="i" class="seccion">
        <p v-if="s.titulo" class="titulo-seccion">{{ s.titulo }}</p>
        <div v-for="f in s.filas" :key="f.titulo" class="fila">
          <span class="nombre-fila">{{ f.titulo }}</span>
          <span v-for="c in f.celdas" :key="c.lugar.ubicacion.id" class="celda" :class="{ marcada: c.lugar.ubicacion.id === actual.principal!.ubicacion.id, ocupada: c.ocupada }"
            :data-codigo="c.lugar.ubicacion.codigo" :data-prueba="c.lugar.ubicacion.id === actual.principal!.ubicacion.id ? 'lugar-marcado' : undefined">{{ c.titulo }}</span>
        </div>
      </div>
    </div>
  </section>
</template>

<style scoped>
.minimapa { display: grid; grid-template-columns: minmax(14rem, 1fr) minmax(16rem, 1.3fr); grid-template-areas: 'productos detalle' 'mapa mapa' 'frente frente';
  gap: .75rem; margin: .75rem 0; padding: .75rem; border: 1px solid var(--linea); border-radius: 8px; background: #fff; }
.productos { grid-area: productos; list-style: none; margin: 0; padding: 0; display: grid; gap: .35rem; align-content: start; }
.productos button { display: flex; gap: .6rem; align-items: center; width: 100%; min-height: 44px; padding: .4rem .6rem; text-align: left; font: inherit;
  border: 1px solid var(--linea); border-radius: 6px; background: #fff; cursor: pointer; color: inherit; }
.productos button.elegida { border-color: #b05a17; box-shadow: 0 0 0 2px #b05a1733; }
.numero { flex: none; display: grid; place-items: center; width: 2rem; height: 2rem; border-radius: 50%; background: #b05a17; color: #fff; font-weight: 700; }
.numero.local { background: #1565c0; }
.numero.sinUbicar { background: #757575; }
.texto { display: grid; min-width: 0; }
.texto small { color: var(--suave); }
.detalle { grid-area: detalle; display: grid; gap: .25rem; align-content: start; }
.codigo { margin: 0; font-size: 2.4rem; font-weight: 800; letter-spacing: .02em; font-variant-numeric: tabular-nums; line-height: 1.1; }
.palabras { margin: 0; font-size: 1.1rem; }
.sacar { margin: 0; font-size: 1.1rem; }
.sacar b { font-size: 1.4rem; }
.otras { margin: 0; color: var(--suave); }
.aviso-grande { margin: 0; display: grid; gap: .25rem; font-size: 2rem; font-weight: 800; padding: .75rem 1rem; border-radius: 8px; }
.aviso-grande small { font-size: 1rem; font-weight: 400; }
.aviso-grande.local { background: #e3f2fd; color: #0d47a1; }
.aviso-grande.sin { background: #f1f1f1; color: #424242; }
.mapa { grid-area: mapa; position: relative; height: 16rem; border-radius: 6px; overflow: hidden; }
.capa { position: absolute; inset: 0; width: 100%; height: 100%; pointer-events: none; }
.capa circle { fill: #b05a17; stroke: #fff; opacity: .85; }
.capa .actual circle { fill: #c62828; opacity: 1; }
.capa text { fill: #fff; font-weight: 700; }
.frente { grid-area: frente; display: grid; gap: .35rem; }
.titulo-frente, .titulo-seccion { margin: 0; font-weight: 600; }
.fila { display: flex; gap: .35rem; align-items: center; flex-wrap: wrap; }
.nombre-fila { width: 5.5rem; flex: none; color: var(--suave); font-size: .85rem; }
.celda { flex: 1 1 4rem; min-height: 2.25rem; display: grid; place-items: center; padding: .25rem; border: 1px solid var(--linea); border-radius: 4px; font-size: .85rem; background: #fafafa; }
.celda.ocupada { background: #f3efe6; }
.celda.marcada { background: #b05a17; border-color: #b05a17; color: #fff; font-weight: 700; }
@media (max-width: 40rem) {
  .minimapa { grid-template-columns: 1fr; grid-template-areas: 'detalle' 'productos' 'mapa' 'frente'; padding: .5rem; }
  .codigo { font-size: 2rem; }
  .mapa { height: 12rem; }
}
</style>
