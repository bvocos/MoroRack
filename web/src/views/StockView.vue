<script setup lang="ts">
import { computed, defineAsyncComponent, nextTick, onMounted, ref, watch } from 'vue'
import { usarTrabajoPendiente } from '@/version'
import { useRoute, useRouter } from 'vue-router'
import { AxiosError } from 'axios'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import SelectButton from 'primevue/selectbutton'
import Checkbox from 'primevue/checkbox'
import RecepcionesStock from './RecepcionesStock.vue'
import ClasificacionAbc from './ClasificacionAbc.vue'
import InventarioCiclico from './InventarioCiclico.vue'
import SelectorUbicacion from '@/views/SelectorUbicacion.vue'
import CargaInicial from '@/views/CargaInicial.vue'
import FotoProducto from '@/views/FotoProducto.vue'
import ContarTodo from '@/views/ContarTodo.vue'
import { http, mensajeError } from '@/shared/api/httpClient'
import { sesion } from '@/sesion'
import { hace } from '@/dux'
import LoteStock from './LoteStock.vue'
import type { Documento } from '@/deposito/modelo'
import {
  cantidadEscrita, ColaDeLecturas, conReintentos, conUbicacion, falta, indicacion, leerCantidad, limpiarLectura, nombreCompleto, barrasMasChico, nuevoIdLectura, pasoInicial,
  pedidoDe, textoLocal, variante, verCantidad, type ArticuloStock, type DatosLocal, type FichaUbicacion, type Lectura, type Modo, type Paso, type ResultadoLectura,
} from '@/stock'

const Vista3D = defineAsyncComponent(() => import('@/deposito/Vista3D.vue'))

interface Movimiento {
  id: number
  fechaHora: string
  motivo: 'Guardar' | 'Mover' | 'Retirar' | 'Deshacer'
  cantidad: number
  articulo: ArticuloStock
  desde: { id: string; codigo: string } | null
  hacia: { id: string; codigo: string } | null
  deshecho: boolean
  puedeDeshacer: boolean
  otroArticuloEnLaGaveta: boolean
}
type Consulta =
  | { tipo: 'ubicacion'; ubicacion: FichaUbicacion; contenido: { articulo: ArticuloStock; cantidad: number }[] }
  | { tipo: 'articulo'; articulo: ArticuloStock; ubicaciones: { ubicacion: FichaUbicacion; cantidad: number; fija: boolean; conteo: {cantidad:number;usuario:string;fechaHora:string}|null }[]; ubicado: number; revisionStock:number; verificado:number; sinVerificar:number; pendiente:number|null; diferencia:number|null
    pagadoSinRetirar: number; falta: number; sobrante: number; local: DatosLocal | null }

const ruta = useRoute()
const router = useRouter()
const enRecepcion=ref(false)
function volverDeRecepcion(){
  enRecepcion.value=false
  void cargarRecientes()
  enfocar()
}
const ciclos=ref(false)
const abc=ref(false)
const puedeMover = computed(() => sesion.puede('stock.mover'))
const puedeConfigurar = computed(() => sesion.puede('stock.configurar'))
const modos = computed(() => [
  ...(puedeMover.value ? [{ valor: 'guardar', texto: 'Guardar' }, { valor: 'mover', texto: 'Mover' }, { valor: 'retirar', texto: 'Retirar' }] : []),
  { valor: 'consultar', texto: 'Consultar' },
])
const inicial = (ruta.query.modo as Modo | undefined) ?? (puedeMover.value ? 'guardar' : 'consultar')
const paso = ref<Paso>(pasoInicial(modos.value.some(m => m.valor === inicial) ? inicial : 'consultar'))
const modo = computed({
  get: () => paso.value.modo,
  set: (m: Modo) => { if (m) pedirCambio(() => { paso.value = pasoInicial(m); limpiar(); void router.replace({ query: { modo: m } }) }) },
})

const lectura = ref('')
const cantidadTexto = ref('1')
const campo = ref<{ $el: HTMLInputElement } | null>(null)
type Aviso = { tipo: 'error' | 'warn' | 'success' | 'info'; texto: string }
const aviso = ref<Aviso | null>(null)
/** Lo que dice la cola: lecturas no tomadas o descartadas. Va aparte para no tapar el resultado de la lectura. */
const avisoCola = ref<string | null>(null)
const consulta = ref<Consulta | null>(null)
const recientes = ref<Movimiento[]>([])

/** Lo que se manda a la API, completo: con el origen y el destino del momento de la lectura y su identificador. */
type PedidoMovimiento = NonNullable<ReturnType<typeof pedidoDe>> & { idLectura: string; revisionStock?:number; sectorId?:string; nota?:string }
/** Los códigos de origen y destino de un pedido, para decir qué quedó sin confirmar. */
type Lugares = { desde: string | null; hacia: string | null }

/** Una lectura que espera que la persona elija algo. Mientras exista, no se toman lecturas nuevas. */
type Eleccion =
  | { tipo: 'variante'; texto: string; articulos: ArticuloStock[]; cantidad: number | null; paso: Paso; idLectura: string }
  | { tipo: 'red'; articulo: ArticuloStock; pedido: PedidoMovimiento; lugares: Lugares }
const eleccion = ref<Eleccion | null>(null)
const variantes = computed(() => eleccion.value?.tipo === 'variante' ? eleccion.value.articulos : [])
const sinConfirmar = computed(() => eleccion.value?.tipo === 'red' ? eleccion.value : null)

const cantidad = computed(() => leerCantidad(cantidadTexto.value))
/**
 * En Guardar, el LOCAL como destino: se elige una vez y cada producto escaneado queda marcado «en el local», sin ubicación
 * ni cantidad (lo que hay ahí se calcula con Dux). Escanear una ubicación vuelve a guardar en el depósito.
 */
const alLocal = ref(false)
interface GuardadoLocal { idLectura: string; articulo: ArticuloStock; yaEstaba: boolean; deshecho: boolean }
const guardadosLocal = ref<GuardadoLocal[]>([])
/** Marcas «en el local» cuya respuesta se perdió: al volver a escanear el producto se reintenta con el mismo identificador. */
const localSinConfirmar = new Map<string, string>()
/** Se guardó en el depósito algo marcado Local y, según Dux, ya no queda ninguno en el local: se ofrece quitar la marca. */
const quitarMarcaDe = ref<ArticuloStock | null>(null)
const progresivo=ref(false)
const enCarga=computed(()=>progresivo.value && paso.value.modo==='guardar')
const sector=ref('')
const lote=ref<InstanceType<typeof LoteStock>>()
const seleccionado=computed(()=>enCarga.value && consulta.value?.tipo==='articulo'?consulta.value:null)
const accion=ref<'asignar'|'contar'>('asignar')
const listo=ref(false)
const bloqueado=computed(()=>ocupado.value || !!eleccion.value)
const cantidadFisica=computed(()=>/^0+([.,]0{1,3})?$/.test(cantidadTexto.value.trim())?0:cantidad.value)
const textoIndicacion = computed(() => enCarga.value ? 'Escaneá ubicación y producto en cualquier orden.'
  : alLocal.value ? 'Escaneá los productos que van al LOCAL, uno detrás de otro.' : indicacion(paso.value))
watch(modo,()=>{progresivo.value=false; alLocal.value=false})
watch(progresivo,()=>{sector.value=''; listo.value=false; accion.value='asignar'; limpiar()})
watch(accion,()=>{cantidadTexto.value=accion.value==='contar'?'':'1'})
watch(sector,()=>{if(enCarga.value) paso.value=pasoInicial('guardar')})

async function refrescar(id:string) {
  listo.value=false
  void lote.value?.actualizar()
  if(seleccionado.value?.articulo.id!==id) return
  try {
    const {data}=await http.get('/stock/articulos/'+id)
    if(seleccionado.value?.articulo.id===id) consulta.value={tipo:'articulo',...data}
  } catch {
    consulta.value=null
    avisoCola.value='Volvé a leer el producto para actualizar el resumen.'
  }
}
async function confirmarCarga() {
  const ficha=seleccionado.value
  const u=paso.value.destino
  const n=accion.value==='contar'?cantidadFisica.value:cantidad.value
  if(!ficha || !u || n===null || !listo.value || bloqueado.value) return
  const id=ficha.articulo.id
  const datos={idLectura:nuevoIdLectura(),revisionStock:ficha.revisionStock,sectorId:sector.value||undefined}
  const contar=accion.value==='contar'
  listo.value=false
  await porLaCola(async()=>{
    if(!contar) {
      const pedido=pedidoDe(paso.value,id,n)
      if(!pedido) return 'mal'
      return registrar(ficha.articulo,{...pedido,...datos,nota:'Carga progresiva'},{desde:null,hacia:u.codigo})
    }
    try {
      const p={...datos,articuloId:id,ubicacionId:u.id,cantidad:n}
      await conReintentos(()=>http.post('/stock/conteos',p),esDeRed)
      aviso.value={tipo:'success',texto:'Conteo registrado en '+u.codigo+'. El saldo no se modificó.'}
      cantidadTexto.value=''
      await refrescar(id)
      return 'bien'
    } catch(e) {
      aviso.value={tipo:'error',texto:mensajeError(e)}
      await refrescar(id)
      return 'mal'
    }
  })
}

const previewGuardar=ref<ArticuloStock|null>(null)
/** «Contar todo» del producto consultado. */
const contando=ref<string|null>(null)
async function finContar(contado:boolean){
  const id=contando.value
  contando.value=null
  if(contado && id) await consultarArticulo(id)
  enfocar(true)
}
/** El producto del último aviso (guardar, mover, retirar): su foto va al lado. */
const fotoDe=ref<ArticuloStock|null>(null)
function limpiar() {
  previewGuardar.value=null
  alLocal.value = false
  quitarMarcaDe.value = null
  deLaLista.value = null
  aviso.value = null
  avisoCola.value = null
  eleccion.value = null
  consulta.value = null
  enfocar()
}

/**
 * Vuelve a la pistola. Si la persona está escribiendo en otro campo (la cantidad, un filtro), no le saca el foco: una respuesta que
 * llega tarde mandaba lo que se estaba tipeando al campo de lectura. Enter en la cantidad sí vuelve (forzar).
 */
function enfocar(forzar = false) {
  void nextTick(() => {
    const activo = document.activeElement
    const propio = campo.value?.$el as HTMLElement | undefined
    const escribiendo = activo !== propio && (activo instanceof HTMLTextAreaElement
      || activo instanceof HTMLInputElement && !['checkbox', 'radio', 'button', 'submit'].includes(activo.type))
    if (!forzar && escribiendo) return
    propio?.focus()
  })
}

/** Cambiar de modo o de ubicaciones descarta lo pendiente: si es un movimiento sin confirmar, se pregunta antes. */
const cambioPendiente = ref<(() => void) | null>(null)
/** El selector de modo marca solo el botón tocado: si el cambio queda en espera, se redibuja con el modo de verdad. */
const claveModos = ref(0)
function pedirCambio(cambio: () => void) {
  if (sinConfirmar.value) { cambioPendiente.value = cambio; claveModos.value++ }
  else cambio()
}
function cambiarIgual() {
  const cambio = cambioPendiente.value
  cambioPendiente.value = null
  descartarEleccion()
  cambio?.()
}
async function reintentarAntes() {
  cambioPendiente.value = null
  await reintentar()
}

const queMovimiento = (cantidad: number, a: ArticuloStock, l: Lugares) =>
  `${verCantidad(cantidad)} × ${nombreCompleto(a)}${l.desde ? ` de ${l.desde}` : ''}${l.hacia ? ` a ${l.hacia}` : ''}`

// ——— Lecturas ———

function queFalta(): string | null {
  const e = eleccion.value
  if (!e) return null
  if (e.tipo === 'variante') return `el talle o color de ${e.texto}`
  return `si reintentás ${queMovimiento(e.pedido.cantidad, e.articulo, e.lugares)}, que no se confirmó`
}

const cola = new ColaDeLecturas(procesarUna, queFalta, (texto) => { avisoCola.value = texto })
const ocupado = ref(false)

async function leer() {
  const texto = limpiarLectura(lectura.value)
  lectura.value = ''
  ocupado.value = true
  try {
    await cola.leer(texto)
  } finally {
    ocupado.value = cola.ocupada
    enfocar()
  }
}

/** Lo elegido se registra por la cola: mientras tanto, las lecturas nuevas no entran. */
async function porLaCola(accion: () => Promise<ResultadoLectura>) {
  avisoCola.value = null
  ocupado.value = true
  try {
    await cola.elegir(accion)
  } finally {
    ocupado.value = cola.ocupada
    enfocar()
  }
}

async function procesarUna(texto: string): Promise<ResultadoLectura> {
  avisoCola.value = null
  const escrita = cantidadEscrita(texto)
  if (escrita !== null) {
    cantidadTexto.value = verCantidad(escrita)
    aviso.value = { tipo: 'info', texto: `El próximo producto va por ${verCantidad(escrita)}.` }
    return 'bien'
  }
  // El identificador es de esta lectura: lo usan los reintentos y lo que se elija después.
  const idLectura = nuevoIdLectura()
  try {
    const { data } = await conReintentos(() => http.get<Lectura>('/stock/lectura', { params: { codigo: texto } }), esDeRed)
    if (data.tipo === 'ubicacion') return await conLugar(data.ubicacion)
    if (data.tipo === 'articulo') {
      if (data.articulos.length === 1) return await conArticulo(data.articulos[0]!, idLectura, cantidad.value, paso.value)
      eleccion.value = { tipo: 'variante', texto, articulos: data.articulos, cantidad: cantidad.value, paso: { ...paso.value }, idLectura }
      aviso.value = { tipo: 'info', texto: `${texto} tiene ${data.articulos.length} variantes: elegí cuál.` }
      return 'eleccion'
    }
    aviso.value = { tipo: data.tipo === 'nada' ? 'error' : 'warn', texto: data.mensaje }
  } catch (e) {
    aviso.value = { tipo: 'error', texto: mensajeError(e) }
  }
  return 'mal'
}

/** La respuesta no llegó: se cortó la red o tardó demasiado. Un error con respuesta (409, 400) no es de red. */
const esDeRed = (e: unknown) => e instanceof AxiosError && !e.response

async function conLugar(u: FichaUbicacion): Promise<ResultadoLectura> {
  alLocal.value = false
  if(enCarga.value && paso.value.destino?.id!==u.id) listo.value=true
  if (paso.value.modo === 'consultar') { await consultarUbicacion(u.id); return 'bien' }
  previewGuardar.value=null
  fotoDe.value=null
  paso.value = conUbicacion(paso.value, u)
  aviso.value = { tipo: 'info', texto: `${u.codigo}: ${u.descripcion}.` }
  // Se había tocado «Guardar» en la lista antes de elegir dónde: ahora que hay lugar, se guarda.
  const p = deLaLista.value
  if (p && !falta(paso.value)) { deLaLista.value = null; return guardarDeLaLista(p.articulo, p.cantidad, p.faltaVista) }
  return 'bien'
}

// ——— Desde el selector y la lista de la carga inicial ———

const selector = ref<{ refrescar: () => Promise<void> } | null>(null)
const carga = ref<{ recargar: (ya?: boolean) => void } | null>(null)
/** Lo tocado en la lista que espera que se elija dónde guardarlo. */
const deLaLista = ref<{ articulo: ArticuloStock; cantidad: number; faltaVista: number | undefined } | null>(null)

/** Qué se elige en el selector según el modo y lo que ya está. */
const tituloSelector = computed(() => {
  const p = paso.value
  if (p.modo === 'guardar') return 'Dónde guardás'
  if (p.modo === 'retirar') return 'De dónde sacás'
  return !p.origen || p.destino ? 'De dónde sale' : 'A dónde va'
})
const elegidaEnSelector = computed(() => paso.value.destino?.id ?? paso.value.origen?.id ?? null)
/** Con una elección pendiente o un movimiento sin confirmar, la ubicación no se cambia. */
const bloqueoSelector = computed(() => {
  const que = queFalta()
  return que ? `Antes de cambiar de ubicación, decidí ${que}.` : null
})

async function elegirDelSelector(u: FichaUbicacion) {
  if (bloqueoSelector.value) { aviso.value = { tipo: 'warn', texto: bloqueoSelector.value }; return }
  await porLaCola(() => conLugar(u))
}

/** «Guardar 12» u otra cantidad desde la lista: va por la misma cola que la pistola, con su propio identificador. */
async function guardarDesdeLista(a: ArticuloStock, n: number, faltaVista: number | undefined) {
  if (paso.value.modo !== 'guardar') return
  if (alLocal.value) { await porLaCola(() => guardarEnLocal(a, nuevoIdLectura())); return }
  if (falta(paso.value)) {
    deLaLista.value = { articulo: a, cantidad: n, faltaVista }
    aviso.value = { tipo: 'info', texto: `Elegí dónde guardar ${verCantidad(n)} × ${nombreCompleto(a)}: tocá un lugar o escaneá su código.` }
    enfocar()
    return
  }
  await porLaCola(() => guardarDeLaLista(a, n, faltaVista))
}

function guardarDeLaLista(a: ArticuloStock, n: number, faltaVista: number | undefined): Promise<ResultadoLectura> {
  const pedido = pedidoDe(paso.value, a.id, n, faltaVista)
  if (!pedido) return Promise.resolve('mal')
  return registrar(a, { ...pedido, idLectura: nuevoIdLectura() }, { desde: null, hacia: paso.value.destino?.codigo ?? null })
}

/** Después de cada movimiento: la lista, el avance y el frente del selector se ponen al día. */
function alDia() {
  carga.value?.recargar()
  void selector.value?.refrescar()
}

/** Un producto leído, con las ubicaciones del momento de la lectura (no las que haya en pantalla después). */
async function conArticulo(a: ArticuloStock, idLectura: string, n: number | null, donde: Paso): Promise<ResultadoLectura> {
  if(enCarga.value && donde.modo==='guardar') {
    await elegirProducto(a.id)
    return listo.value?'bien':'mal'
  }
  if (donde.modo === 'consultar') { await consultarArticulo(a.id); return 'bien' }
  fotoDe.value = a
  if (donde.modo === 'guardar' && alLocal.value) return guardarEnLocal(a, idLectura)
  if(donde.modo==='guardar' && !donde.destino && !deLaLista.value) {
    previewGuardar.value=a
    aviso.value={tipo:'info',texto:nombreCompleto(a)+' · Elegí ubicación y volvé a escanear para guardar.'}
    return 'bien'
  }
  if (falta(donde)) { aviso.value = { tipo: 'warn', texto: falta(donde)! }; return 'mal' }
  if (n === null) { aviso.value = { tipo: 'error', texto: 'La cantidad no es válida: usá números con coma, hasta tres decimales.' }; return 'mal' }
  const pedido = pedidoDe(donde, a.id, n)
  if (!pedido) return 'mal'
  return registrar(a, { ...pedido, idLectura }, { desde: donde.origen?.codigo ?? null, hacia: donde.destino?.codigo ?? null })
}

/** Se eligió la variante: va con la cantidad, las ubicaciones y el identificador de la lectura original. */
async function elegirVariante(a: ArticuloStock) {
  const e = eleccion.value
  if (e?.tipo !== 'variante') return
  eleccion.value = null
  await porLaCola(() => conArticulo(a, e.idLectura, e.cantidad, e.paso))
}

/** Manda exactamente el pedido indicado. Si falla, la elección que queda guarda ese mismo pedido. */
async function registrar(a: ArticuloStock, pedido: PedidoMovimiento, lugares: Lugares): Promise<ResultadoLectura> {
  quitarMarcaDe.value = null
  try {
    const { data } = await conReintentos(() => http.post('/stock/movimientos', pedido), esDeRed)
    const donde = data.hacia ?? data.desde
    const verbo = { Guardar: 'Guardaste', Mover: 'Moviste', Retirar: 'Sacaste' }[data.motivo as 'Guardar' | 'Mover' | 'Retirar']
    const texto = `${verbo} ${verCantidad(pedido.cantidad)} × ${nombreCompleto(a)}. En ${donde.ubicacion.codigo} quedan ${verCantidad(donde.saldo)}.`
    // Más de lo que dice Dux: se avisa sin frenar, porque Dux también puede estar mal.
    const sobra = data.existencia?.sobrante as number | undefined
    aviso.value = sobra && sobra > 0 && data.existencia.dux !== null
      ? { tipo: 'warn', texto: `${texto} Ojo: ya hay ${verCantidad(sobra)} más de lo que dice Dux (${verCantidad(data.existencia.dux)}). Revisá el conteo o Dux.` }
      : { tipo: 'success', texto }
    cantidadTexto.value = '1'
    if (data.motivo === 'Guardar' && data.existencia?.enLocal && data.existencia.local === 0) quitarMarcaDe.value = a
    if(pedido.revisionStock!==undefined) await refrescar(a.id)
    void cargarRecientes()
    alDia()
    return 'bien'
  } catch (e) {
    const r = e instanceof AxiosError ? e.response : undefined
    if (r?.status === 409 && r.data?.motivo === 'faltaCambio') carga.value?.recargar(true)
    if (esDeRed(e)) {
      // No se sabe si quedó registrado: reintentar con el mismo identificador nunca lo duplica.
      eleccion.value = { tipo: 'red', articulo: a, pedido, lugares }
      aviso.value = { tipo: 'error', texto: `No hay conexión: no se sabe si quedó registrado ${queMovimiento(pedido.cantidad, a, lugares)}.` }
      return 'eleccion'
    }
    aviso.value = { tipo: r?.status === 409 ? 'warn' : 'error', texto: mensajeError(e) }
    return 'mal'
  }
}

/** El mismo pedido, con el mismo identificador: si ya había quedado registrado, la API devuelve el original. */
async function reintentar() {
  const e = sinConfirmar.value
  if (!e) return
  eleccion.value = null
  await porLaCola(() => registrar(e.articulo, e.pedido, e.lugares))
}

/** Se deja de lado lo que esperaba una elección. */
function descartarEleccion() {
  const e = eleccion.value
  eleccion.value = null
  deLaLista.value = null
  if (e?.tipo === 'red') aviso.value = { tipo: 'warn', texto: 'Descartado. Revisá «Lo último que hiciste» antes de volver a escanearlo: puede haber quedado registrado.' }
  else if (e) aviso.value = { tipo: 'info', texto: 'Descartado: no se registró nada.' }
  enfocar()
}

// ——— El LOCAL ———

function alternarLocal() {
  if (alLocal.value) { alLocal.value = false; aviso.value = null; enfocar(true); return }
  pedirCambio(() => {
    paso.value = pasoInicial('guardar')
    limpiar()
    alLocal.value = true
    aviso.value = { tipo: 'info', texto: 'Guardás en el LOCAL: escaneá los productos seguidos. Quedan marcados «en el local», sin ubicación ni cantidad.' }
  })
}

/**
 * Marca un producto «en el local». Con el mismo identificador, un reintento por un corte no se registra dos veces: si se perdió
 * la respuesta, volver a escanear ese producto reusa el identificador de antes, y lo que contesta es lo que pasó la primera vez.
 */
async function guardarEnLocal(a: ArticuloStock, nuevo: string): Promise<ResultadoLectura> {
  const idLectura = localSinConfirmar.get(a.id) ?? nuevo
  localSinConfirmar.set(a.id, idLectura)
  try {
    const { data } = await conReintentos(() => http.post('/stock/local/marcar', { articuloId: a.id, idLectura }), esDeRed)
    localSinConfirmar.delete(a.id)
    if (!guardadosLocal.value.some((g) => g.idLectura === idLectura))
      guardadosLocal.value = [{ idLectura, articulo: a, yaEstaba: data.yaEstaba, deshecho: false }, ...guardadosLocal.value].slice(0, 12)
    aviso.value = { tipo: 'success', texto: data.yaEstaba ? `${nombreCompleto(a)} ya estaba en el local.` : `${nombreCompleto(a)}: quedó en el local.` }
    alDia()
    return 'bien'
  } catch (e) {
    if (!esDeRed(e)) localSinConfirmar.delete(a.id)
    aviso.value = esDeRed(e)
      ? { tipo: 'error', texto: `No hay conexión: no se sabe si ${nombreCompleto(a)} quedó en el local. Volvé a escanearlo: no se registra dos veces.` }
      : { tipo: 'warn', texto: mensajeError(e) }
    return 'mal'
  }
}

async function deshacerLocal(g: GuardadoLocal) {
  try {
    const { data } = await conReintentos(() => http.post('/stock/local/deshacer', { idLectura: g.idLectura }), esDeRed)
    g.deshecho = true
    aviso.value = data.quitada
      ? { tipo: 'success', texto: `Deshecho: ${nombreCompleto(g.articulo)} ya no está marcado en el local.` }
      : { tipo: 'info', texto: `${nombreCompleto(g.articulo)} sigue marcado en el local: ya estaba de antes o se cambió después.` }
    alDia()
  } catch (e) {
    aviso.value = { tipo: 'warn', texto: mensajeError(e) }
  } finally {
    enfocar()
  }
}

async function quitarMarcaLocal(a: ArticuloStock) {
  try {
    await http.put('/stock/articulos/local', { ids: [a.id], enLocal: false })
    quitarMarcaDe.value = null
    aviso.value = { tipo: 'success', texto: `${nombreCompleto(a)} ya no está marcado en el local.` }
    alDia()
  } catch (e) {
    aviso.value = { tipo: 'warn', texto: mensajeError(e) }
  } finally {
    enfocar(true)
  }
}

/** «Pasar al local» desde una ubicación: retira esa cantidad y marca Local, en una sola operación. */
interface Pase { articulo: ArticuloStock; ubicacion: { id: string; codigo: string }; hay: number; texto: string; idLectura: string; sinConfirmar: boolean; enviando: boolean; error: string | null }
const pase = ref<Pase | null>(null)
/** Recargar por una versión nueva perdería las lecturas sin enviar o sin confirmar. */
usarTrabajoPendiente(() => cola.ocupada || sinConfirmar.value || pase.value?.enviando || pase.value?.sinConfirmar ? 'lecturas de la pistola sin enviar o sin confirmar' : null)
function pasarAlLocal(articulo: ArticuloStock, ubicacion: { id: string; codigo: string }, hay: number) {
  pase.value = { articulo, ubicacion, hay, texto: verCantidad(hay), idLectura: nuevoIdLectura(), sinConfirmar: false, enviando: false, error: null }
}
function cerrarPase() {
  if (pase.value?.enviando) return
  pase.value = null
  enfocar(true)
}
async function confirmarPase() {
  const p = pase.value
  if (!p || p.enviando) return
  const n = leerCantidad(p.texto)
  if (n === null || n <= 0 || n > p.hay) { p.error = `Escribí una cantidad mayor que cero y de hasta ${verCantidad(p.hay)}.`; return }
  p.enviando = true
  p.error = null
  try {
    // Si se corta, se reintenta con el mismo identificador: nunca se retira dos veces.
    const { data } = await conReintentos(() => http.post('/stock/local/pasar', { articuloId: p.articulo.id, ubicacionId: p.ubicacion.id, cantidad: n, idLectura: p.idLectura }), esDeRed)
    pase.value = null
    void cargarRecientes()
    alDia()
    // La consulta se pone al día antes del aviso: al consultar se limpia el aviso anterior.
    try {
      if (consulta.value?.tipo === 'ubicacion') await consultarUbicacion(consulta.value.ubicacion.id)
      else if (consulta.value?.tipo === 'articulo') await consultarArticulo(consulta.value.articulo.id)
    } catch { /* el pase ya quedó registrado */ }
    aviso.value = { tipo: 'success', texto: `Pasaste ${verCantidad(n)} × ${nombreCompleto(p.articulo)} de ${p.ubicacion.codigo} al local. En ${p.ubicacion.codigo} quedan ${verCantidad(data.quedan)}.` }
  } catch (e) {
    if (esDeRed(e)) {
      p.sinConfirmar = true
      p.error = 'Se cortó la conexión: no se sabe si quedó registrado. Reintentá cuando vuelva: no se retira dos veces.'
    } else p.error = mensajeError(e)
  } finally {
    p.enviando = false
  }
}

// ——— Consultar ———

async function consultarUbicacion(id: string) {
  const { data } = await http.get(`/stock/ubicaciones/${id}`)
  consulta.value = { tipo: 'ubicacion', ...data }
  aviso.value = null
}

async function elegirProducto(id:string) {
  consulta.value=null
  listo.value=false
  try {
    await consultarArticulo(id)
    listo.value=true
  } catch(e) { aviso.value={tipo:'error',texto:mensajeError(e)} }
}
async function consultarArticulo(id: string) {
  const { data } = await http.get(`/stock/articulos/${id}`)
  consulta.value = { tipo: 'articulo', ...data }
  aviso.value = null
}

/** Ir de una ubicación a uno de sus artículos, o al revés. */
async function abrir(tipo: 'ubicacion' | 'articulo', id: string) {
  try {
    if (tipo === 'ubicacion') await consultarUbicacion(id)
    else await consultarArticulo(id)
  } catch (e) {
    aviso.value = { tipo: 'error', texto: mensajeError(e) }
  }
}

// ——— Configuración del artículo ———

const fijaTexto = ref('')
async function configurar(cambio: { ubicacionFijaId?: string | null; noSeGuarda?: boolean }) {
  if (consulta.value?.tipo !== 'articulo') return
  const a = consulta.value.articulo
  try {
    await http.put(`/stock/articulos/${a.id}/configuracion`, {
      ubicacionFijaId: cambio.ubicacionFijaId !== undefined ? cambio.ubicacionFijaId : a.ubicacionFija?.id ?? null,
      noSeGuarda: cambio.noSeGuarda ?? a.noSeGuarda,
    })
    fijaTexto.value = ''
    await consultarArticulo(a.id)
  } catch (e) {
    aviso.value = { tipo: 'warn', texto: mensajeError(e) }
  }
}

/** «Está en el local»: no se ubica en el depósito; lo que hay ahí se calcula con Dux. */
async function marcarLocal(enLocal: boolean) {
  if (consulta.value?.tipo !== 'articulo') return
  const a = consulta.value.articulo
  try {
    await http.put('/stock/articulos/local', { ids: [a.id], enLocal })
    await consultarArticulo(a.id)
    carga.value?.recargar(true)
  } catch (e) {
    aviso.value = { tipo: 'warn', texto: mensajeError(e) }
  }
}

async function fijarEn() {
  const texto = limpiarLectura(fijaTexto.value)
  if (!texto) return
  try {
    const { data } = await http.get<Lectura>('/stock/lectura', { params: { codigo: texto } })
    if (data.tipo !== 'ubicacion') { aviso.value = { tipo: 'warn', texto: 'mensaje' in data ? data.mensaje : `«${texto}» no es una ubicación.` }; return }
    await configurar({ ubicacionFijaId: data.ubicacion.id })
  } catch (e) {
    aviso.value = { tipo: 'error', texto: mensajeError(e) }
  }
}

// ——— En el 3D ———

const documento = ref<Documento | null>(null)
const viendo3D = ref(false)
const resaltados = computed(() => {
  const c = consulta.value
  if (!c) return []
  if (c.tipo === 'ubicacion') return [c.ubicacion.codigo]
  return c.ubicaciones.filter(u => u.cantidad > 0 || u.fija).map(u => u.ubicacion.codigo)
})

async function ver3D() {
  try {
    if (!documento.value) {
      const { data } = await http.get('/deposito')
      if (!data.plano) { aviso.value = { tipo: 'warn', texto: 'Todavía no hay un plano guardado.' }; return }
      documento.value = { plano: data.plano, sectores: data.sectores, estanterias: data.estanterias, zonas: data.zonas, contenedores: data.contenedores ?? [] }
    }
    viendo3D.value = true
  } catch (e) {
    aviso.value = { tipo: 'error', texto: mensajeError(e) }
  }
}

// ——— Lo último propio ———

async function cargarRecientes() {
  if (!puedeMover.value) return
  try {
    recientes.value = (await http.get<Movimiento[]>('/stock/movimientos', { params: { mios: true, limite: 8 } })).data
  } catch { /* Es una ayuda: si falla, el resto sigue. */ }
}

async function deshacer(m: Movimiento) {
  let reintento = false
  try {
    // Si se corta la red, se repite: un deshacer ya hecho contesta «deshecho» y no se registra otra vez.
    const r = await conReintentos(() => http.post<{ paseAlLocal?: { quitada: boolean } }>(`/stock/movimientos/${m.id}/deshacer`).catch((e) => {
      if (reintento && e instanceof AxiosError && e.response?.data?.motivo === 'deshecho') return null
      if (esDeRed(e)) reintento = true
      throw e
    }), esDeRed)
    const pase = r?.data?.paseAlLocal
    const marca = !pase ? '' : pase.quitada
      ? ' También se quitó la marca «en el local».'
      : ' La marca «en el local» queda: ya estaba de antes o se cambió después.'
    await cargarRecientes()
    alDia()
    if (consulta.value?.tipo === 'ubicacion') await consultarUbicacion(consulta.value.ubicacion.id)
    else if(consulta.value?.tipo==='articulo') await consultarArticulo(consulta.value.articulo.id)
    // Después de las consultas, que limpian el aviso.
    aviso.value = { tipo: 'success', texto: `Deshecho: ${resumen(m)}.${marca}` }
  } catch (e) {
    aviso.value = { tipo: 'warn', texto: mensajeError(e) }
  } finally {
    enfocar()
  }
}

function resumen(m: Movimiento): string {
  const que = `${verCantidad(m.cantidad)} × ${nombreCompleto(m.articulo)}`
  if (m.motivo === 'Guardar') return `guardó ${que} en ${m.hacia?.codigo}`
  if (m.motivo === 'Retirar') return `sacó ${que} de ${m.desde?.codigo}`
  if (m.motivo === 'Mover') return `movió ${que} de ${m.desde?.codigo} a ${m.hacia?.codigo}`
  return `deshizo ${que}`
}

watch(() => ruta.query.articulo, (id) => { if (typeof id === 'string') { paso.value = pasoInicial('consultar'); void abrir('articulo', id) } }, { immediate: true })
onMounted(() => { void cargarRecientes(); enfocar() })
</script>

<template>
  <RecepcionesStock v-if="enRecepcion && puedeMover" @volver="volverDeRecepcion"/>
  <template v-else>
  <h1>Stock</h1>
  <Button label="Clasificación ABC" icon="pi pi-chart-bar" :disabled="bloqueado || !!deLaLista" @click="abc=true"/>
  <Dialog v-model:visible="abc" modal header="Clasificación ABC" :style="{width:'54rem',maxWidth:'98vw'}" @hide="enfocar">
    <ClasificacionAbc v-if="abc" :gestiona="puedeConfigurar"/>
  </Dialog>
  <Button v-if="puedeMover || puedeConfigurar" label="Inventarios cíclicos" icon="pi pi-list-check" :disabled="bloqueado || !!deLaLista" @click="ciclos=true"/>
  <Dialog v-model:visible="ciclos" modal header="Inventarios cíclicos" :style="{width:'48rem',maxWidth:'98vw'}" @hide="enfocar">
    <InventarioCiclico v-if="ciclos"/>
  </Dialog>
  <Button v-if="puedeMover" label="Recepciones" icon="pi pi-inbox" :disabled="bloqueado || !!deLaLista" @click="enRecepcion=true" />
  <RouterLink to="/stock/comparacion">Conciliar inventario con Dux</RouterLink>
  <p class="nota">Lo que hay en cada ubicación del depósito, según lo que se guarda y se saca con la pistola.</p>

  <SelectButton :key="claveModos" v-model="modo" :options="modos" option-label="texto" option-value="valor" :allow-empty="false" class="modos" aria-label="Qué vas a hacer" />

  <section class="lector" :class="paso.modo">
    <label v-if="modo==='guardar'"><input v-model="progresivo" type="checkbox" :disabled="bloqueado"> Carga progresiva con confirmación</label>
    <LoteStock v-if="enCarga" ref="lote" v-model:sector="sector" :bloqueado="bloqueado" :articulo="seleccionado?.articulo" :configurar="puedeConfigurar" @elegir="id=>porLaCola(()=>conArticulo(id,nuevoIdLectura(),cantidad,paso))" @clasificado="refrescar" />
    <div v-if="paso.modo !== 'consultar'" class="lugares" aria-live="polite">
      <span v-if="paso.modo !== 'guardar'" class="lugar" :class="{ vacio: !paso.origen }"><small>Sale de</small><b>{{ paso.origen?.codigo ?? '—' }}</b></span>
      <span v-if="paso.modo !== 'retirar'" class="lugar" :class="{ vacio: !paso.destino && !alLocal, local: alLocal }" data-prueba="destino"><small>{{ paso.modo === 'guardar' ? 'Guardás en' : 'Va a' }}</small><b>{{ alLocal ? 'LOCAL' : paso.destino?.codigo ?? '—' }}</b></span>
      <Button v-if="paso.modo === 'guardar' && !enCarga" :label="alLocal ? 'LOCAL ✓' : 'LOCAL'" icon="pi pi-shop" size="large" :outlined="!alLocal" class="boton-local"
        :aria-pressed="alLocal" :disabled="bloqueado" data-prueba="destino-local" :title="alLocal ? 'Volver a guardar en el depósito' : 'Guardar en el LOCAL: no pide ubicación ni cantidad'" @mousedown.prevent @click="alternarLocal" />
      <Button v-if="paso.origen || paso.destino" label="Cambiar" icon="pi pi-refresh" text size="small" @click="pedirCambio(() => { paso = pasoInicial(paso.modo); limpiar() })" />
    </div>

    <form class="campos" @submit.prevent>
      <div class="campo principal">
        <label for="s-lectura">{{ textoIndicacion }}</label>
        <InputText id="s-lectura" ref="campo" v-model="lectura" placeholder="Escaneá o escribí y Enter" autocomplete="off" autocapitalize="characters" enterkeyhint="go" fluid @keydown.enter.prevent="leer" />
      </div>
      <div v-if="paso.modo !== 'consultar' && !alLocal" class="campo cantidad">
        <label for="s-cantidad">Cantidad</label>
        <InputText id="s-cantidad" v-model="cantidadTexto" inputmode="decimal" autocomplete="off" :invalid="(enCarga && accion==='contar'?cantidadFisica:cantidad) === null" fluid @keydown.enter.prevent="enfocar(true)" @focus="($event.target as HTMLInputElement).select()" />
      </div>
    </form>
    <div v-if="enCarga" class="progresivo">
      <strong>{{ seleccionado ? nombreCompleto(seleccionado.articulo) : 'Falta producto' }}</strong>
      <small v-if="seleccionado && !listo && !bloqueado">Para continuar, escaneá el producto o una nueva ubicación.</small>
      <label><input v-model="accion" type="radio" value="asignar" :disabled="bloqueado"> Sumar a la ubicación</label>
      <label><input v-model="accion" type="radio" value="contar" :disabled="bloqueado"> Conteo físico total</label>
      <small>{{ accion==='contar'?'Registrá el total contado en este lugar, incluso cero. No ajusta saldos.':'Solo se suma al confirmar. Para trasladar stock ya localizado usá Mover.' }}</small>
      <Button :label="accion==='contar'?'Registrar conteo':'Confirmar asignación'" :disabled="!seleccionado || !paso.destino || !listo || bloqueado || (accion==='contar'?cantidadFisica:cantidad)===null" @click="confirmarCarga"/>
    </div>
    <small v-else-if="alLocal" class="ayuda">Cada producto escaneado queda marcado «en el local», sin ubicación ni cantidad: lo que hay ahí se calcula con Dux. Escaneá una ubicación para volver a guardar en el depósito.</small>
    <small v-else-if="paso.modo !== 'consultar'" class="ayuda">Cada lectura de un producto suma la cantidad (1 si no la cambiás). También podés escanear y escribir «*3» para que el próximo vaya por 3.</small>

    <div v-if="aviso" class="con-foto">
      <FotoProducto v-if="fotoDe" :articulo-id="fotoDe.id" :nombre="nombreCompleto(fotoDe)" @cerrada="enfocar(true)" />
      <Message :severity="aviso.tipo" class="aviso" role="status">{{ aviso.texto }}</Message>
    </div>
    <Message v-if="avisoCola" severity="warn" class="aviso" role="alert">{{ avisoCola }}</Message>
    <div v-if="quitarMarcaDe" class="variantes" data-prueba="ofrecer-quitar-marca">
      <span>{{ nombreCompleto(quitarMarcaDe) }} está marcado «en el local», pero según Dux ya no queda ninguno ahí.</span>
      <Button label="Quitar la marca" icon="pi pi-times" severity="secondary" @mousedown.prevent @click="quitarMarcaLocal(quitarMarcaDe)" />
      <Button label="Dejarla" severity="secondary" text @mousedown.prevent @click="quitarMarcaDe = null; enfocar(true)" />
    </div>
    <div v-if="variantes.length" class="variantes">
      <Button v-for="a in variantes" :key="a.id" :label="[variante(a) || a.nombre, barrasMasChico(a.codigosBarra)].filter(Boolean).join(' · ')" severity="secondary" outlined @click="elegirVariante(a)" />
      <Button label="Descartar" severity="secondary" text @click="descartarEleccion" />
    </div>
    <div v-if="sinConfirmar" class="variantes">
      <Button label="Reintentar" icon="pi pi-refresh" @click="reintentar" />
      <Button label="Descartar" severity="secondary" text @click="descartarEleccion" />
    </div>
    <div v-if="deLaLista" class="variantes" data-prueba="espera-lugar">
      <span>Espera lugar: {{ verCantidad(deLaLista.cantidad) }} × {{ nombreCompleto(deLaLista.articulo) }}</span>
      <Button label="Descartar" severity="secondary" text @mousedown.prevent @click="deLaLista = null; aviso = { tipo: 'info', texto: 'Descartado: no se registró nada.' }; enfocar()" />
    </div>
  </section>

  <SelectorUbicacion
    :producto="paso.modo==='guardar' ? (enCarga ? (accion==='asignar' ? seleccionado?.articulo.id : undefined) : (deLaLista?.articulo.id ?? previewGuardar?.id)) : undefined"
    :cantidad="deLaLista?.cantidad ?? cantidad ?? 0" :sector="enCarga ? sector : ''" v-if="paso.modo !== 'consultar'" ref="selector" :titulo="tituloSelector" :elegida-id="elegidaEnSelector" :bloqueado="bloqueoSelector"
    @elegir="elegirDelSelector" @reenfocar="enfocar(true)" />

  <!-- La carga progresiva de José y la carga inicial no se muestran juntas: cada una tiene su lista. -->
  <CargaInicial v-if="paso.modo === 'guardar' && !enCarga" ref="carga" :bloqueado="!!bloqueoSelector" :puede-marcar="puedeMover" :puede-configurar="puedeConfigurar" @guardar="guardarDesdeLista" @reenfocar="enfocar(true)" />

  <section v-if="consulta?.tipo === 'ubicacion'" class="consulta">
    <header>
      <div><h2>{{ consulta.ubicacion.codigo }}</h2><small>{{ consulta.ubicacion.descripcion }}</small></div>
      <Button label="Ver en 3D" icon="pi pi-box" outlined @click="ver3D" />
    </header>
    <p v-if="!consulta.contenido.length" class="nota">Está vacía.</p>
    <ul v-else class="lista">
      <li v-for="c in consulta.contenido" :key="c.articulo.id">
        <button type="button" class="enlace" @click="abrir('articulo', c.articulo.id)">
          <strong>{{ c.articulo.nombre }}</strong>
          <small>{{ [variante(c.articulo), barrasMasChico(c.articulo.codigosBarra)].filter(Boolean).join(' · ') }}</small>
        </button>
        <Button v-if="puedeMover && c.cantidad > 0 && !c.articulo.noSeGuarda" label="Pasar al local" icon="pi pi-shop" text size="small" data-prueba="pasar-local" @click="pasarAlLocal(c.articulo, consulta.ubicacion, c.cantidad)" />
        <b class="numero">{{ verCantidad(c.cantidad) }}</b>
      </li>
    </ul>
  </section>

  <section v-else-if="consulta?.tipo === 'articulo'" class="consulta">
    <header>
      <FotoProducto :articulo-id="consulta.articulo.id" :nombre="nombreCompleto(consulta.articulo)" @cerrada="enfocar(true)" />
      <div>
        <h2>{{ consulta.articulo.nombre }}</h2>
        <small>{{ [variante(consulta.articulo), barrasMasChico(consulta.articulo.codigosBarra)].filter(Boolean).join(' · ') }}</small>
      </div>
      <Button v-if="puedeMover && !consulta.articulo.noSeGuarda" label="Contar todo" icon="pi pi-list-check" outlined data-prueba="contar-todo-abrir" @click="contando = consulta.articulo.id" />
      <Button label="Ver en 3D" icon="pi pi-box" outlined :disabled="!resaltados.length" @click="ver3D" />
    </header>
    <p class="totales">
      <span>Ubicado: <b>{{ verCantidad(consulta.ubicado) }}</b></span>
      <span v-if="!consulta.local">Pendiente de localizar: <b>{{ consulta.pendiente===null?'sin dato':verCantidad(consulta.pendiente) }}</b></span>
      <span>Ubicado − Dux: <b>{{ consulta.diferencia===null?'sin dato':verCantidad(consulta.diferencia) }}</b></span>
      <span>Verificado físicamente: <b>{{ consulta.ubicaciones.some(u=>u.conteo)?verCantidad(consulta.verificado):'sin conteos' }}</b></span>
      <span>Ubicado sin verificar: <b>{{ verCantidad(consulta.sinVerificar) }}</b></span>
      <span>Dux: <b>{{ consulta.articulo.stockDux === null ? 'sin dato' : verCantidad(consulta.articulo.stockDux) }}</b></span>
      <span v-if="consulta.pagadoSinRetirar">Pagado sin retirar: <b>{{ verCantidad(consulta.pagadoSinRetirar) }}</b></span>
      <span v-if="consulta.local" data-prueba="local"><b>{{ textoLocal(consulta.local) }}</b></span>
      <span v-else-if="consulta.falta && consulta.falta !== consulta.pendiente">Falta ubicar, con lo pagado sin retirar: <b>{{ verCantidad(consulta.falta) }}</b></span>
    </p>
    <Message v-if="consulta.articulo.noSeGuarda" severity="info">Marcado como «no se guarda en el depósito».</Message>
    <p v-else-if="!consulta.ubicaciones.length" class="nota">No está en ninguna ubicación.</p>
    <ul v-else class="lista">
      <li v-for="u in consulta.ubicaciones" :key="u.ubicacion.id" :class="{ fija: u.fija }">
        <button type="button" class="enlace" @click="abrir('ubicacion', u.ubicacion.id)">
          <strong>{{ u.ubicacion.codigo }} <span v-if="u.fija" class="etiqueta">fija</span></strong>
          <small>{{ u.ubicacion.descripcion }}</small>
          <small v-if="u.conteo">Contado {{ verCantidad(u.conteo.cantidad) }} · diferencia {{ verCantidad(Math.round((u.conteo.cantidad-u.cantidad)*1000)/1000) }} · {{ u.conteo.usuario }} · {{ new Date(u.conteo.fechaHora).toLocaleString('es-AR') }}</small>
        </button>
        <Button v-if="puedeMover && u.cantidad > 0 && !consulta.articulo.noSeGuarda" label="Pasar al local" icon="pi pi-shop" text size="small" data-prueba="pasar-local" @click="pasarAlLocal(consulta.articulo, u.ubicacion, u.cantidad)" />
        <b class="numero" :class="{ cero: !u.cantidad }">{{ verCantidad(u.cantidad) }}</b>
      </li>
    </ul>
    <div v-if="puedeMover && !puedeConfigurar" class="configuracion">
      <label class="tilde"><Checkbox :model-value="!!consulta.articulo.enLocal" binary :disabled="consulta.articulo.noSeGuarda" @update:model-value="marcarLocal($event)" /> Está en el local (no se ubica en el depósito)</label>
    </div>
    <div v-if="puedeConfigurar" class="configuracion">
      <form class="fija" @submit.prevent="fijarEn">
        <label for="s-fija">Ubicación fija</label>
        <InputText id="s-fija" v-model="fijaTexto" :placeholder="consulta.articulo.ubicacionFija?.codigo ?? 'Escaneá un nivel, nicho o cajón'" autocomplete="off" autocapitalize="characters" :disabled="consulta.articulo.noSeGuarda" />
        <Button type="submit" label="Fijar" :disabled="!fijaTexto.trim()" />
        <Button v-if="consulta.articulo.ubicacionFija" label="Quitar" severity="secondary" text @click="configurar({ ubicacionFijaId: null })" />
      </form>
      <label class="tilde"><Checkbox :model-value="!!consulta.articulo.enLocal" binary :disabled="consulta.articulo.noSeGuarda" @update:model-value="marcarLocal($event)" /> Está en el local (no se ubica en el depósito)</label>
      <label class="tilde"><Checkbox :model-value="consulta.articulo.noSeGuarda" binary :disabled="consulta.articulo.enLocal" @update:model-value="configurar({ noSeGuarda: $event, ubicacionFijaId: $event ? null : undefined })" /> No se guarda en el depósito (servicios, envíos, insumos)</label>
    </div>
  </section>

  <section v-if="guardadosLocal.length" class="recientes" data-prueba="guardados-local">
    <h2>Guardados en el local</h2>
    <ul class="lista">
      <li v-for="g in guardadosLocal" :key="g.idLectura" :class="{ deshecho: g.deshecho }" :data-codigo="g.articulo.codigo">
        <div><span>{{ nombreCompleto(g.articulo) }}</span><small>{{ g.yaEstaba ? 'ya estaba en el local' : g.deshecho ? 'deshecho' : 'en el local' }}</small></div>
        <Button v-if="!g.deshecho" label="Deshacer" icon="pi pi-undo" text size="small" @mousedown.prevent @click="deshacerLocal(g)" />
      </li>
    </ul>
  </section>

  <section v-if="recientes.length" class="recientes">
    <h2>Lo último que hiciste</h2>
    <ul class="lista">
      <li v-for="m in recientes" :key="m.id" :class="{ deshecho: m.deshecho }">
        <div><span>{{ resumen(m) }}</span><small>{{ hace(m.fechaHora) }}<template v-if="m.deshecho">, deshecho</template><template v-if="m.otroArticuloEnLaGaveta">, con otro artículo en la gaveta</template></small></div>
        <Button v-if="m.puedeDeshacer" label="Deshacer" icon="pi pi-undo" text size="small" @click="deshacer(m)" />
      </li>
    </ul>
  </section>

  <Dialog :visible="!!cambioPendiente" modal header="Hay un movimiento sin confirmar" :style="{ width: '28rem', maxWidth: '94vw' }" @update:visible="cambioPendiente = null; enfocar()">
    <p v-if="sinConfirmar">Se cortó la conexión y no se sabe si quedó registrado {{ queMovimiento(sinConfirmar.pedido.cantidad, sinConfirmar.articulo, sinConfirmar.lugares) }}.</p>
    <p>Si cambiás ahora, se descarta. Reintentarlo nunca lo cuenta dos veces.</p>
    <template #footer>
      <Button label="Descartar y cambiar" severity="secondary" text @click="cambiarIgual" />
      <Button label="Reintentar primero" icon="pi pi-refresh" @click="reintentarAntes" />
    </template>
  </Dialog>

  <Dialog :visible="!!pase" modal header="Pasar al local" :style="{ width: '28rem', maxWidth: '94vw' }" data-prueba="dialogo-pase" @update:visible="cerrarPase">
    <form v-if="pase" class="pase" @submit.prevent="confirmarPase">
      <p>Sale de <b>{{ pase.ubicacion.codigo }}</b> (hay {{ verCantidad(pase.hay) }}) y queda marcado «en el local»: <b>{{ nombreCompleto(pase.articulo) }}</b>.</p>
      <label for="pase-cantidad">Cantidad</label>
      <InputText id="pase-cantidad" v-model="pase.texto" inputmode="decimal" autocomplete="off" :disabled="pase.sinConfirmar || pase.enviando" autofocus />
      <Message v-if="pase.error" :severity="pase.sinConfirmar ? 'error' : 'warn'" role="alert">{{ pase.error }}</Message>
      <div class="variantes">
        <Button type="submit" :label="pase.sinConfirmar ? 'Reintentar' : 'Pasar al local'" :icon="pase.sinConfirmar ? 'pi pi-refresh' : 'pi pi-shop'" :loading="pase.enviando" data-prueba="confirmar-pase" />
        <Button label="Cancelar" severity="secondary" text :disabled="pase.enviando" @click="cerrarPase" />
      </div>
      <small v-if="pase.sinConfirmar">Si cancelás, revisá «Lo último que hiciste»: puede haber quedado registrado.</small>
    </form>
  </Dialog>

  <ContarTodo :articulo-id="contando" @cerrar="finContar" />
  <Dialog v-model:visible="viendo3D" modal :header="resaltados.join(', ')" class="dialogo3d" :style="{ width: '64rem', maxWidth: '98vw' }" @hide="enfocar(true)">
    <div class="marco3d"><Vista3D v-if="documento && viendo3D" :documento="documento" :resaltados="resaltados" /></div>
  </Dialog>
  </template>
</template>

<style scoped>
.modos { margin: 1rem 0; flex-wrap: wrap; }
.lector { display: grid; gap: .6rem; padding: 1rem; background: #fff; border: 1px solid var(--linea); border-radius: 8px; }
.lugares { display: flex; flex-wrap: wrap; align-items: center; gap: .5rem; }
.lugar { display: grid; padding: .35rem .7rem; border-radius: 6px; background: #fdf4ec; border-left: 4px solid #e8873a; line-height: 1.2; }
.lugar small { color: var(--suave); font-size: var(--letra-min); }
.lugar b { font-size: 1.15rem; letter-spacing: .02em; }
.lugar.vacio { background: #f1efe8; border-left-color: var(--linea); }
.lugar.local { background: #e9f3ec; border-left-color: #2f7d4a; }
.boton-local { font-weight: 700; letter-spacing: .06em; min-width: 8rem; }
.pase { display: grid; gap: .6rem; }
.pase p { margin: 0; }
.campos { display: flex; flex-wrap: wrap; gap: .6rem 1rem; align-items: end; }
.principal { flex: 1 1 18rem; }
.principal :deep(input) { font-size: 1.2rem; padding: .7rem .8rem; }
.cantidad { flex: 0 0 7rem; }
.cantidad :deep(input) { font-size: 1.2rem; padding: .7rem .8rem; text-align: right; font-variant-numeric: tabular-nums; }
.ayuda { color: var(--suave); }
.aviso { margin: 0; }
.con-foto { display: flex; gap: .6rem; align-items: center; }
.con-foto .aviso { flex: 1; min-width: 0; }
.variantes { display: flex; flex-wrap: wrap; align-items: center; gap: .5rem; }
.consulta, .recientes { margin-top: 1.5rem; }
.consulta header { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: start; gap: .5rem 1rem; }
.consulta header > div { flex: 1; min-width: 12rem; }
h2 { font-size: 1.25rem; margin: 0; }
header small { color: var(--suave); }
.totales,.progresivo { display:flex; flex-wrap:wrap; align-items:center; gap:.75rem; margin:.75rem 0; }
.progresivo strong,.progresivo small { flex-basis:100%; }
.lista { list-style: none; margin: .5rem 0 0; padding: 0; border-top: 1px solid var(--linea); }
.lista li { display: flex; justify-content: space-between; align-items: center; gap: 1rem; padding: .6rem 0; border-bottom: 1px solid var(--linea); }
.lista li > div { display: grid; }
.lista small { color: var(--suave); }
.lista li.fija { background: #fdf4ec; }
.lista li.deshecho span { text-decoration: line-through; color: var(--suave); }
.enlace { display: grid; text-align: left; background: none; border: 0; padding: 0; font: inherit; color: inherit; cursor: pointer; overflow-wrap: anywhere; }
.enlace:hover strong { text-decoration: underline; }
.numero { font-size: 1.25rem; font-variant-numeric: tabular-nums; white-space: nowrap; }
.numero.cero { color: var(--suave); font-weight: 500; }
.etiqueta { font-size: var(--letra-min); font-weight: 600; text-transform: uppercase; background: #e8873a; color: #fff; padding: .05rem .35rem; border-radius: 4px; vertical-align: middle; }
.configuracion { display: grid; gap: .75rem; margin-top: 1rem; padding: .9rem 1rem; background: #fff; border: 1px solid var(--linea); border-radius: 8px; }
.fija { display: flex; flex-wrap: wrap; align-items: center; gap: .5rem; }
.fija label { font-weight: 600; }
.tilde { display: flex; align-items: center; gap: .6rem; cursor: pointer; }
.marco3d { height: min(70vh, 40rem); }
@media (max-width: 40rem) {
  .cantidad { flex: 1 1 100%; }
  .marco3d { height: 75vh; }
}
</style>
