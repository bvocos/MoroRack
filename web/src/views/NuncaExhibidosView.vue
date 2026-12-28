<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { AxiosError } from 'axios'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import { http, mensajeError } from '@/shared/api/httpClient'
import { sesion } from '@/sesion'
import { barrasMasChico, conReintentos, leerCantidad, nombreCompleto, nuevoIdLectura, variante, verCantidad, type ArticuloStock } from '@/stock'

/**
 * Los productos con stock que nunca pasaron por el local, agrupados por código: si se exhibió un talle o un color, el modelo
 * cuenta como exhibido. Se ven la cantidad, dónde está, la marca y la categoría; se exportan y se pasan al local desde acá.
 */
interface Lugar { id: string; codigo: string; cantidad: number }
interface Variante { articulo: ArticuloStock; dux: number; ubicado: number; ubicaciones: Lugar[] }
interface Modelo { codigo: string; nombre: string; marca: string | null; categoria: string | null; cantidad: number; ubicado: number; ubicaciones: Lugar[]; variantes: Variante[] }
interface Respuesta { registroDesde: string | null; total: number; modelos: Modelo[]; marcas: string[]; categorias: string[] }

const puedeMover = computed(() => sesion.puede('stock.mover'))
const buscar = ref('')
const marca = ref('')
const categoria = ref('')
const datos = ref<Respuesta | null>(null)
const cargando = ref(false)
const error = ref<string | null>(null)
const aviso = ref<string | null>(null)
const abiertos = ref<Set<string>>(new Set())

let pedido = 0
async function cargar() {
  const yo = ++pedido
  cargando.value = true
  try {
    const { data } = await http.get<Respuesta>('/stock/nunca-exhibidos', {
      params: { buscar: buscar.value.trim() || undefined, marca: marca.value || undefined, categoria: categoria.value || undefined },
    })
    if (yo !== pedido) return
    datos.value = data
    error.value = null
  } catch (e) {
    if (yo === pedido) error.value = mensajeError(e)
  } finally {
    if (yo === pedido) cargando.value = false
  }
}
let tecleo = 0
watch(buscar, () => { window.clearTimeout(tecleo); tecleo = window.setTimeout(() => void cargar(), 300) })
watch([marca, categoria], () => void cargar())
onMounted(() => void cargar())

function alternar(codigo: string) {
  const s = new Set(abiertos.value)
  if (s.has(codigo)) s.delete(codigo)
  else s.add(codigo)
  abiertos.value = s
}

const fecha = (valor: string | null) => valor ? new Date(valor).toLocaleDateString('es-AR', { day: 'numeric', month: 'numeric', year: 'numeric' }) : null
const lugares = (u: Lugar[]) => u.map(x => `${x.codigo} (${verCantidad(x.cantidad)})`).join(', ')

// ——— Exportar ———

function celda(v: string | number | null) {
  if (typeof v === 'number') return String(v).replace('.', ',')
  const texto = v ?? ''
  return '"' + (/^\s*[=+@-]/.test(texto) ? "'" : '') + texto.replaceAll('"', '""') + '"'
}
function exportar() {
  const filas = [['Nombre', 'Talle', 'Color', 'Código de barras', 'Marca', 'Categoría', 'Stock Dux', 'Ubicado', 'Ubicaciones'].map(celda).join(';')]
  for (const m of datos.value?.modelos ?? [])
    for (const v of m.variantes)
      filas.push([v.articulo.nombre, v.articulo.talle, v.articulo.color, barrasMasChico(v.articulo.codigosBarra), m.marca, m.categoria, v.dux, v.ubicado, lugares(v.ubicaciones)].map(celda).join(';'))
  const enlace = document.createElement('a')
  enlace.href = URL.createObjectURL(new Blob(['\uFEFF' + filas.join('\r\n')], { type: 'text/csv;charset=utf-8' }))
  enlace.download = `nunca-exhibidos-${new Date().toISOString().slice(0, 10)}.csv`
  enlace.click()
  URL.revokeObjectURL(enlace.href)
}

// ——— Pasar al local ———

const esDeRed = (e: unknown) => e instanceof AxiosError && !e.response
interface Pase { variante: Variante; lugarId: string | null; texto: string; idLectura: string; sinConfirmar: boolean; enviando: boolean; error: string | null }
const pase = ref<Pase | null>(null)
const lugarElegido = computed(() => pase.value?.variante.ubicaciones.find(u => u.id === pase.value?.lugarId) ?? null)

function pasar(v: Variante) {
  const primero = v.ubicaciones[0] ?? null
  pase.value = { variante: v, lugarId: primero?.id ?? null, texto: primero ? verCantidad(primero.cantidad) : '', idLectura: nuevoIdLectura(), sinConfirmar: false, enviando: false, error: null }
}
function cerrarPase() {
  if (!pase.value?.enviando) pase.value = null
}
async function confirmarPase() {
  const p = pase.value
  if (!p || p.enviando) return
  const lugar = lugarElegido.value
  const n = lugar ? leerCantidad(p.texto) : null
  if (lugar && (n === null || n <= 0 || n > lugar.cantidad)) { p.error = `Escribí una cantidad mayor que cero y de hasta ${verCantidad(lugar.cantidad)}.`; return }
  p.enviando = true
  p.error = null
  try {
    // Con el mismo identificador, un reintento por un corte no se registra dos veces.
    if (lugar) await conReintentos(() => http.post('/stock/local/pasar', { articuloId: p.variante.articulo.id, ubicacionId: lugar.id, cantidad: n, idLectura: p.idLectura }), esDeRed)
    else await conReintentos(() => http.post('/stock/local/marcar', { articuloId: p.variante.articulo.id, idLectura: p.idLectura }), esDeRed)
    pase.value = null
    aviso.value = lugar
      ? `Pasaste ${verCantidad(n!)} × ${nombreCompleto(p.variante.articulo)} de ${lugar.codigo} al local.`
      : `${nombreCompleto(p.variante.articulo)} quedó marcado en el local.`
    await cargar()
  } catch (e) {
    if (esDeRed(e)) { p.sinConfirmar = true; p.error = 'Se cortó la conexión: no se sabe si quedó registrado. Reintentá cuando vuelva: no se cuenta dos veces.' }
    else p.error = mensajeError(e)
  } finally {
    p.enviando = false
  }
}
</script>

<template>
  <h1>Nunca se exhibieron</h1>
  <p class="nota">
    Productos con stock que nunca pasaron por el local. Se agrupan por modelo: si se exhibió un talle o un color, el modelo cuenta como exhibido.
    <RouterLink to="/local">Volver al local</RouterLink>
  </p>
  <Message v-if="datos" severity="info" data-prueba="registro-desde">
    Hay registro desde el {{ fecha(datos.registroDesde) ?? 'día de hoy' }}: lo que se exhibió antes de esa fecha no figura.
  </Message>

  <div class="filtros">
    <InputText v-model="buscar" placeholder="Buscar por nombre o código de barras" autocomplete="off" aria-label="Buscar entre los que nunca se exhibieron" data-prueba="buscar-exhibidos" />
    <select v-model="marca" aria-label="Marca">
      <option value="">Todas las marcas</option>
      <option v-for="m in datos?.marcas ?? []" :key="m" :value="m">{{ m }}</option>
    </select>
    <select v-model="categoria" aria-label="Categoría">
      <option value="">Todas las categorías</option>
      <option v-for="c in datos?.categorias ?? []" :key="c" :value="c">{{ c }}</option>
    </select>
    <Button label="Exportar" icon="pi pi-download" severity="secondary" outlined :disabled="!datos?.modelos.length" data-prueba="exportar-exhibidos" @click="exportar" />
  </div>

  <Message v-if="error" severity="error">{{ error }}</Message>
  <Message v-if="aviso" severity="success" role="status" data-prueba="aviso-exhibidos" @close="aviso = null">{{ aviso }}</Message>
  <p v-if="datos" class="nota" data-prueba="total-exhibidos">{{ datos.total === 1 ? '1 modelo' : `${verCantidad(datos.total)} modelos` }}</p>
  <p v-if="datos && !datos.modelos.length" class="nota">No hay productos con stock que nunca se hayan exhibido.</p>
  <ul v-else-if="datos" class="modelos" :class="{ cargando }">
    <li v-for="m in datos.modelos" :key="m.codigo" data-prueba="modelo" :data-codigo="m.codigo">
      <div class="fila">
        <div class="producto">
          <strong>{{ m.nombre }}</strong>
          <small>{{ [m.marca, m.categoria].filter(Boolean).join(' · ') }}</small>
        </div>
        <div class="numeros">
          <span>Stock: <b>{{ verCantidad(m.cantidad) }}</b></span>
          <small>{{ m.ubicaciones.length ? lugares(m.ubicaciones) : 'Sin ubicar en el depósito' }}</small>
        </div>
        <Button :label="abiertos.has(m.codigo) ? 'Ocultar variantes' : (m.variantes.length === 1 ? 'Ver detalle' : `Ver ${m.variantes.length} variantes`)"
          :icon="abiertos.has(m.codigo) ? 'pi pi-chevron-up' : 'pi pi-chevron-down'" text size="small" :aria-expanded="abiertos.has(m.codigo)" data-prueba="ver-variantes" @click="alternar(m.codigo)" />
      </div>
      <ul v-if="abiertos.has(m.codigo)" class="variantes">
        <li v-for="v in m.variantes" :key="v.articulo.id" data-prueba="variante" :data-id="v.articulo.id">
          <div class="producto">
            <span>{{ [variante(v.articulo) || v.articulo.nombre, barrasMasChico(v.articulo.codigosBarra)].filter(Boolean).join(' · ') }}</span>
            <small>Dux: {{ verCantidad(v.dux) }} · {{ v.ubicaciones.length ? lugares(v.ubicaciones) : 'sin ubicar' }}</small>
          </div>
          <Button v-if="puedeMover" label="Pasar al local" icon="pi pi-shop" size="small" outlined data-prueba="pasar-local" @click="pasar(v)" />
        </li>
      </ul>
    </li>
  </ul>

  <Dialog :visible="!!pase" modal header="Pasar al local" :style="{ width: '28rem', maxWidth: '94vw' }" @update:visible="cerrarPase">
    <form v-if="pase" class="pase" @submit.prevent="confirmarPase">
      <p><b>{{ nombreCompleto(pase.variante.articulo) }}</b> queda marcado «en el local».</p>
      <template v-if="pase.variante.ubicaciones.length">
        <label for="pase-lugar">Sale de</label>
        <select id="pase-lugar" v-model="pase.lugarId" class="p-inputtext" :disabled="pase.sinConfirmar || pase.enviando">
          <option v-for="u in pase.variante.ubicaciones" :key="u.id" :value="u.id">{{ u.codigo }} (hay {{ verCantidad(u.cantidad) }})</option>
        </select>
        <label for="pase-cantidad">Cantidad</label>
        <InputText id="pase-cantidad" v-model="pase.texto" inputmode="decimal" autocomplete="off" :disabled="pase.sinConfirmar || pase.enviando" />
      </template>
      <p v-else class="nota">No está ubicado en el depósito: sólo se marca. Lo que hay en el local se calcula con Dux.</p>
      <Message v-if="pase.error" :severity="pase.sinConfirmar ? 'error' : 'warn'" role="alert">{{ pase.error }}</Message>
      <div class="botones">
        <Button type="submit" :label="pase.sinConfirmar ? 'Reintentar' : 'Pasar al local'" :icon="pase.sinConfirmar ? 'pi pi-refresh' : 'pi pi-shop'" :loading="pase.enviando" data-prueba="confirmar-pase" />
        <Button label="Cancelar" severity="secondary" text :disabled="pase.enviando" @click="cerrarPase" />
      </div>
    </form>
  </Dialog>
</template>

<style scoped>
.filtros { display: flex; flex-wrap: wrap; gap: .75rem; align-items: center; margin: 1rem 0; }
.filtros .p-inputtext { flex: 1 1 16rem; }
.filtros select { font: inherit; padding: .5rem; border: 1px solid #cbd5e1; border-radius: 6px; max-width: 100%; }
.modelos, .variantes { list-style: none; margin: 0; padding: 0; }
.modelos { border-top: 1px solid var(--linea); }
.modelos.cargando { opacity: .6; }
.modelos > li { padding: .6rem 0; border-bottom: 1px solid var(--linea); }
.fila { display: grid; grid-template-columns: minmax(0, 2fr) minmax(0, 1.5fr) auto; gap: .4rem 1rem; align-items: center; }
.producto, .numeros { display: grid; overflow-wrap: anywhere; }
small { color: var(--suave); }
.variantes { margin: .5rem 0 0 1rem; display: grid; gap: .4rem; }
.variantes li { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: .5rem 1rem; padding: .4rem .6rem; background: #faf8f3; border-radius: 6px; }
.pase { display: grid; gap: .6rem; }
.pase p { margin: 0; }
.botones { display: flex; flex-wrap: wrap; gap: .5rem; }
@media (max-width: 40rem) {
  .fila { grid-template-columns: minmax(0, 1fr); }
  .variantes { margin-left: 0; }
}
</style>
