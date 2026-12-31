<script setup lang="ts">
import SelectorPlanta from '@/deposito/SelectorPlanta.vue'
import { baja } from '@/deposito/plantas'
const plantaId=ref(baja)
import { computed, defineAsyncComponent, nextTick, onMounted, ref, watch } from 'vue'
import SugerenciasGuardar from './SugerenciasGuardar.vue'
import type { DatosGuardar } from '@/sugerencias'
import Button from 'primevue/button'
import Message from 'primevue/message'
import SelectButton from 'primevue/selectbutton'
import { http, mensajeError } from '@/shared/api/httpClient'
import { accesoDe } from '@/deposito/acceso'
import { almacena, ficha } from '@/deposito/mobiliario'
import { codigoEstanteria, type Documento, type Estanteria } from '@/deposito/modelo'
import { armarFrente, resumenContenido, type Lugar } from '@/frente'
import type { ArticuloStock, FichaUbicacion } from '@/stock'

/**
 * Elegir la ubicación sin escanear: una vista 3D chica del depósito (o una lista, si no hay 3D) y, al tocar un mueble, su
 * frente con cada nivel, nicho o cajón como un botón grande. Lo elegido pasa a ser la ubicación, igual que si se hubiera
 * escaneado. Three.js se baja recién al abrirla; en el celular arranca cerrada. Nada de esto toma el foco: la pistola sigue
 * escribiendo en su campo.
 */
const props = defineProps<{
  /** Lo que se está eligiendo, para el título: «dónde guardar», «de dónde sale»… */
  producto?:string
  cantidad:number
  sector:string
  titulo: string
  /** La ubicación elegida ahora (por Id), para marcarla. */
  elegidaId: string | null
  /** Si no se puede cambiar de ubicación, por qué (falta elegir algo, o hay un movimiento sin confirmar). */
  bloqueado: string | null
}>()
const emit = defineEmits<{ elegir: [ubicacion: FichaUbicacion]; reenfocar: [] }>()

const Vista3D = defineAsyncComponent(() => import('@/deposito/Vista3D.vue'))

interface UbicacionPlano { id: string; codigo: string; estanteriaId: string | null; zonaId: string | null; sectorId: string | null; ocupada: boolean }
const esCelular = typeof window !== 'undefined' && window.matchMedia?.('(max-width: 40rem)').matches
const abierto = ref(!esCelular)
const VISTA = 'mororack.stock.selector'
const vista = ref<'3d' | 'lista'>(localStorage.getItem(VISTA) === 'lista' ? 'lista' : '3d')
watch(vista, v => localStorage.setItem(VISTA, v))
const datos = ref<{ documento: Documento | null; ubicaciones: UbicacionPlano[] } | null>(null)
const cargando = ref(false)
const aviso = ref<{ tipo: 'error' | 'warn' | 'info'; texto: string } | null>(null)
const frente = ref<{ mueble: Estanteria; lugares: Lugar[]; lado: 'A' | 'B'; tocada: string | null } | null>(null)
const panelFrente = ref<HTMLElement | null>(null)
const contenidoElegido = ref<{ articulo: ArticuloStock; cantidad: number }[] | null>(null)

const porCodigo = computed(() => new Map((datos.value?.ubicaciones ?? []).map(u => [u.codigo, u])))
const porId = computed(() => new Map((datos.value?.ubicaciones ?? []).map(u => [u.id, u])))
const idDe = (codigo: string) => porCodigo.value.get(codigo)?.id
const elegida = computed(() => (props.elegidaId && porId.value.get(props.elegidaId)) || null)
const recomendada=ref('')
const revision=ref(0)
watch(()=>props.producto,()=>{recomendada.value=''})
const resaltados = computed(() => recomendada.value ? [recomendada.value] : elegida.value ? [elegida.value.codigo] : [])
function actualizarPlano(d:DatosGuardar) {
  const ocupadas=new Set(d.saldos.filter(s=>s.cantidad>0).map(s=>s.ubicacionId))
  datos.value={documento:d.documento.plano?d.documento:null,ubicaciones:d.ubicaciones.map(u=>({
    ...u,ocupada:ocupadas.has(u.id)
  }))}
}
const secciones = computed(() => frente.value ? armarFrente(frente.value.mueble, frente.value.lugares, frente.value.lado) : [])
const doble = computed(() => !!frente.value && !!accesoDe(frente.value.mueble))

/** Para la lista: los muebles que guardan, por pasillo, y los lugares del piso (zonas y sectores). */
const muebles = computed(() => (datos.value?.documento?.estanterias ?? []).filter(almacena)
  .sort((a, b) => a.pasillo - b.pasillo || a.numero - b.numero))
const ocupadosPorMueble = computed(() => {
  const m = new Map<string, number>()
  for (const u of datos.value?.ubicaciones ?? []) if (u.estanteriaId && u.ocupada) m.set(u.estanteriaId, (m.get(u.estanteriaId) ?? 0) + 1)
  return m
})
const delPiso = computed(() => {
  const d = datos.value
  if (!d?.documento) return []
  const zonas = d.documento.zonas.map(z => ({ nombre: `Zona ${z.nombre}`, ubicacion: porCodigo.value.get(z.codigo) }))
  const sectores = d.documento.sectores.map(s => ({ nombre: `Sector ${s.nombre}`, ubicacion: d.ubicaciones.find(u => u.sectorId === s.id) }))
  return [...sectores, ...zonas].filter((x): x is { nombre: string; ubicacion: UbicacionPlano } => !!x.ubicacion)
})

watch(plantaId,()=>{
  datos.value=null
  frente.value=null
  recomendada.value=''
  aviso.value=null
  if(abierto.value)void cargar()
})
async function cargar() {
  if (datos.value || cargando.value) return
  cargando.value = true
  try {
    const { data } = await http.get('/stock/plano',{params:{plantaId:plantaId.value}})
    if(datos.value) return
    const d = data.documento
    datos.value = { documento: d.plano ? { plano: d.plano, sectores: d.sectores, estanterias: d.estanterias, zonas: d.zonas, contenedores:d.contenedores } : null, ubicaciones: data.ubicaciones }
  } catch (e) {
    aviso.value = { tipo: 'error', texto: mensajeError(e) }
  } finally {
    cargando.value = false
  }
}

function alternar() {
  abierto.value = !abierto.value
  if (abierto.value) void cargar()
  emit('reenfocar')
}

/** Tocó un mueble: se abre su frente. Si se le acertó a una caja, queda marcada, pero se elige con el botón. */
async function abrirMueble(estanteriaId: string, ubicacionId: string | null = null) {
  emit('reenfocar')
  const mueble = datos.value?.documento?.estanterias.find(e => e.id === estanteriaId)
  if (!mueble) return
  if (!almacena(mueble)) {
    aviso.value = { tipo: 'warn', texto: `${codigoEstanteria(mueble)} es una mesa: no se guarda nada en ella.` }
    frente.value = null
    return
  }
  aviso.value = null
  try {
    const { data } = await http.get<Lugar[]>('/stock/lugares', { params: { estanteriaId } })
    const tocada = ubicacionId && data.find(l => l.ubicacion.id === ubicacionId)
    frente.value = { mueble, lugares: data, lado: tocada && tocada.cara === 'B' ? 'B' : 'A', tocada: ubicacionId }
    // En el celular el frente queda debajo del 3D: se lo trae a la vista (sin tocar el foco de la pistola).
    await nextTick()
    panelFrente.value?.scrollIntoView({ block: 'nearest', behavior: 'smooth' })
  } catch (e) {
    aviso.value = { tipo: 'error', texto: mensajeError(e) }
  }
}

/** Lo elegido pasa a ser la ubicación, igual que si se hubiera escaneado. */
async function elegirPorId(id: string) {
  emit('reenfocar')
  if (props.bloqueado) { aviso.value = { tipo: 'warn', texto: props.bloqueado }; return }
  try {
    const { data } = await http.get<{ ubicacion: FichaUbicacion; contenido: { articulo: ArticuloStock; cantidad: number }[] }>(`/stock/ubicaciones/${id}`)
    aviso.value = null
    contenidoElegido.value = data.contenido
    emit('elegir', data.ubicacion)
  } catch (e) {
    aviso.value = { tipo: 'error', texto: mensajeError(e) }
  }
}

/** Después de guardar, lo que muestra el frente (y lo elegido) se pone al día. */
async function refrescar() {
  revision.value++
  if (frente.value) {
    try { frente.value.lugares = (await http.get<Lugar[]>('/stock/lugares', { params: { estanteriaId: frente.value.mueble.id } })).data } catch { /* es una ayuda */ }
  }
  if (props.elegidaId) {
    try {
      contenidoElegido.value = (await http.get(`/stock/ubicaciones/${props.elegidaId}`)).data.contenido
      const u = porId.value.get(props.elegidaId)
      if (u) u.ocupada = !!contenidoElegido.value?.length
    } catch { /* es una ayuda */ }
  }
}
watch(() => props.elegidaId, (id) => { if (!id) contenidoElegido.value = null })
defineExpose({ refrescar })

onMounted(() => {
  // Abierto de entrada (computadora y tablet), pero después de que la pantalla ya responde: no la frena.
  if (abierto.value) window.setTimeout(() => void cargar(), 0)
})
</script>

<template>
  <section class="selector" data-prueba="selector">
    <SelectorPlanta v-model="plantaId" :bloqueado="cargando || !!bloqueado"/>
    <SugerenciasGuardar :planta-id="plantaId" v-if="producto" :producto="producto" :cantidad="cantidad" :sector="sector"
      :bloqueado="!!bloqueado" :revision="revision" @marcar="recomendada=$event" @plano="actualizarPlano" @elegir="elegirPorId" />
    <header>
      <Button :label="abierto ? 'Cerrar el plano' : 'Elegir en el plano'" :icon="abierto ? 'pi pi-chevron-up' : 'pi pi-box'" text size="small"
        :aria-expanded="abierto" data-prueba="abrir-plano" @mousedown.prevent @click="alternar" />
      <span class="titulo">{{ titulo }}</span>
      <SelectButton v-if="abierto && datos?.documento" v-model="vista" :options="[{ v: '3d', t: '3D' }, { v: 'lista', t: 'Lista' }]" option-label="t" option-value="v"
        :allow-empty="false" size="small" aria-label="Cómo elegir" @mousedown.prevent @update:model-value="emit('reenfocar')" />
    </header>

    <template v-if="abierto">
      <Message v-if="bloqueado" severity="warn" class="aviso">{{ bloqueado }}</Message>
      <Message v-if="aviso" :severity="aviso.tipo" class="aviso" role="status">{{ aviso.texto }}</Message>
      <p v-if="cargando" class="nota">Cargando el plano…</p>
      <p v-else-if="datos && !datos.documento" class="nota">Todavía no hay un plano guardado: escaneá la etiqueta de la ubicación.</p>

      <div v-if="elegida" class="elegida" data-prueba="elegida">
        <b>{{ elegida.codigo }}</b>
        <span>{{ contenidoElegido ? resumenContenido(contenidoElegido) : '' }}</span>
      </div>

      <div v-if="datos?.documento && vista === '3d'" class="marco3d">
        <Vista3D :documento="datos.documento" :resaltados="resaltados" :id-de="idDe" elegir
          @elegir-mueble="abrirMueble" @elegir-ubicacion="elegirPorId">
          <template #sin-webgl>
            <p class="nota">Este equipo no muestra el 3D: elegí de la lista.</p>
            <button type="button" class="p-button p-button-text" @mousedown.prevent @click="vista = 'lista'">Ver la lista</button>
          </template>
        </Vista3D>
      </div>

      <div v-else-if="datos?.documento" class="lista-lugares" data-prueba="lista-lugares">
        <h3>Muebles</h3>
        <div class="botones">
          <button v-for="e in muebles" :key="e.id" type="button" class="lugar" :class="{ activo: frente?.mueble.id === e.id }" data-prueba="mueble"
            @mousedown.prevent @click="abrirMueble(e.id)">
            <b>{{ codigoEstanteria(e) }}</b><small>{{ ficha(e).nombre }}<template v-if="ocupadosPorMueble.get(e.id)"> · {{ ocupadosPorMueble.get(e.id) }} con algo</template></small>
          </button>
        </div>
        <template v-if="delPiso.length">
          <h3>Zonas y sectores</h3>
          <div class="botones">
            <button v-for="p in delPiso" :key="p.ubicacion.id" type="button" class="lugar" :class="{ elegido: p.ubicacion.id === elegidaId }" data-prueba="piso"
              :data-codigo="p.ubicacion.codigo" :disabled="!!bloqueado" @mousedown.prevent @click="elegirPorId(p.ubicacion.id)">
              <b>{{ p.ubicacion.codigo }}</b><small>{{ p.nombre }}<template v-if="p.ubicacion.ocupada"> · con algo</template></small>
            </button>
          </div>
        </template>
      </div>

      <section v-if="frente" ref="panelFrente" class="frente" data-prueba="frente" :aria-label="`Frente de ${codigoEstanteria(frente.mueble)}`">
        <header>
          <h3>{{ ficha(frente.mueble).nombre }} {{ codigoEstanteria(frente.mueble) }}</h3>
          <SelectButton v-if="doble" v-model="frente.lado" :options="[{ v: 'A', t: 'Mirando desde A' }, { v: 'B', t: 'Mirando desde B' }]" option-label="t" option-value="v"
            :allow-empty="false" size="small" aria-label="Desde qué lado" data-prueba="lado" @mousedown.prevent />
          <Button icon="pi pi-times" text rounded size="small" aria-label="Cerrar el frente" @mousedown.prevent @click="frente = null; emit('reenfocar')" />
        </header>
        <div v-for="(s, i) in secciones" :key="i" class="seccion">
          <h4 v-if="s.titulo">{{ s.titulo }}</h4>
          <div v-for="f in s.filas" :key="f.titulo" class="fila">
            <span class="nombre-fila">{{ f.titulo }}</span>
            <div class="celdas">
              <button v-for="c in f.celdas" :key="c.lugar.ubicacion.id" type="button" class="celda" data-prueba="lugar" :data-codigo="c.lugar.ubicacion.codigo"
                :class="{ ocupada: c.ocupada, elegido: c.lugar.ubicacion.id === elegidaId, tocada: c.lugar.ubicacion.id === frente.tocada }"
                :disabled="!!bloqueado" @mousedown.prevent @click="elegirPorId(c.lugar.ubicacion.id)">
                <b>{{ c.lugar.ubicacion.codigo }}</b>
                <small>{{ c.titulo }}</small>
                <span class="contenido">{{ c.detalle }}</span>
              </button>
            </div>
          </div>
        </div>
      </section>
    </template>
  </section>
</template>

<style scoped>
.selector { display: grid; gap: .5rem; padding: .6rem .8rem; background: #fff; border: 1px solid var(--linea); border-radius: 8px; }
.selector > header { display: flex; flex-wrap: wrap; align-items: center; gap: .4rem .75rem; }
.titulo { color: var(--suave); font-size: .9rem; flex: 1 1 auto; }
.aviso { margin: 0; }
.nota { color: var(--suave); margin: 0; }
.elegida { display: flex; flex-wrap: wrap; gap: .25rem .75rem; align-items: baseline; padding: .35rem .6rem; background: #fdf4ec; border-left: 4px solid #e8873a; border-radius: 6px; }
.elegida b { font-size: 1.05rem; letter-spacing: .02em; }
.elegida span { color: var(--suave); }
.marco3d { height: min(46vh, 26rem); border-radius: 6px; overflow: hidden; }
h3 { font-size: 1rem; margin: .4rem 0 .2rem; }
h4 { font-size: .92rem; margin: .5rem 0 .2rem; color: var(--suave); }
.botones { display: flex; flex-wrap: wrap; gap: .4rem; }
.lugar, .celda { display: grid; align-content: center; gap: .1rem; text-align: left; font: inherit; color: inherit; cursor: pointer;
  background: #faf9f5; border: 1px solid #cbd5e1; border-radius: 8px; padding: .55rem .7rem; min-height: 3.6rem; }
.lugar { min-width: 9rem; }
.lugar small, .celda small { color: var(--suave); font-size: var(--letra-min); }
.lugar:hover:not(:disabled), .celda:hover:not(:disabled) { background: #fdf4ec; border-color: #e8873a; }
.lugar.activo { border-color: #e8873a; box-shadow: inset 0 0 0 1px #e8873a; }
.lugar:disabled, .celda:disabled { cursor: not-allowed; opacity: .6; }
.frente { display: grid; gap: .3rem; padding-top: .3rem; border-top: 1px solid var(--linea); }
.frente header { display: flex; flex-wrap: wrap; align-items: center; gap: .5rem; }
.frente h3 { margin: 0; flex: 1 1 auto; }
.fila { display: grid; grid-template-columns: 6.5rem 1fr; gap: .4rem; align-items: stretch; padding: .2rem 0; border-bottom: 1px dashed var(--linea); }
.nombre-fila { align-self: center; font-size: .85rem; color: var(--suave); }
.celdas { display: flex; flex-wrap: wrap; gap: .4rem; }
.celda { flex: 1 1 0; min-width: 7.5rem; min-height: 4.2rem; }
.celda b { font-size: .95rem; letter-spacing: .01em; overflow-wrap: anywhere; }
.celda .contenido { font-size: .82rem; }
.celda.ocupada { background: #eef4ea; }
.celda.tocada { border-color: #709bd1; box-shadow: inset 0 0 0 1px #709bd1; }
.celda.elegido, .lugar.elegido { background: #fdf4ec; border-color: #e8873a; box-shadow: inset 0 0 0 2px #e8873a; }
@media (max-width: 40rem) {
  .marco3d { height: 52vh; }
  .fila { grid-template-columns: 1fr; }
  .celda { min-width: calc(50% - .2rem); }
}
</style>
