<script setup lang="ts">
import SelectorPlanta from '@/deposito/SelectorPlanta.vue'
const pisoPicking=ref('')
import { computed, defineAsyncComponent, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { usarTrabajoPendiente } from '@/version'
import { usarSinBarraInferior } from '@/interfaz'
import { recorrido } from '@/pedidos'
import DespachoPedidos from './DespachoPedidos.vue'
import ControlEmbalaje from './ControlEmbalaje.vue'
import MinimapaPedido from './MinimapaPedido.vue'
import { useRoute } from 'vue-router'
import { AxiosError } from 'axios'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import Tag from 'primevue/tag'
import { http, mensajeError } from '@/shared/api/httpClient'
import FotoProducto from './FotoProducto.vue'
import { fotosDelPedido } from '@/fotos'
import { sesion } from '@/sesion'
import type { Documento } from '@/deposito/modelo'
import {
  cantidadEscrita, ColaDeLecturas, conReintentos, leerCantidad, limpiarLectura, nombreCompleto, nuevoIdLectura, textoLocal, verCantidad,
  type FichaUbicacion, type Lectura, type ResultadoLectura,
} from '@/stock'
import { accion, accionesLocal, hace, lineasVisibles, marcas, nombreLinea, porResolver, sobraDelDeposito, textoEntrega, textoEnvioTienda, textoEstado, ubicacionesPendientes, type AccionLocal, type DetallePedido, type LineaDetalle } from '@/pedidos'

const Vista3D = defineAsyncComponent(() => import('@/deposito/Vista3D.vue'))

const ruta = useRoute()
const props=defineProps<{pedidoId?:string}>()
const emitir=defineEmits<{actualizado:[pedido:DetallePedido]}>()
const id = computed(() => props.pedidoId??String(ruta.params.id))
const pedido = ref<DetallePedido | null>(null)
/** Las fotos de las líneas, de Tienda Nube: se piden aparte y después del pedido, para no demorarlo. */
const fotos = ref<Record<string, string>>({})
watch(() => [id.value, pedido.value?.lineas.map(l => l.id).join(',') ?? ''] as const, async ([pedidoId, lineasIds], antes) => {
  if (!lineasIds || (antes && antes[0] === pedidoId && antes[1] === lineasIds)) return
  const leidas = await fotosDelPedido(pedidoId)
  if (pedidoId === id.value) fotos.value = leidas
})
watch(pedido,p=>{if(p) emitir('actualizado',p)})
const sugerida=computed(()=>pedido.value?recorrido([pedido.value],pisoPicking.value)[0]:null)
const reservado=(l:LineaDetalle)=>l.ubicaciones.reduce((n,u)=>n+(u.reservado??0),0)
const manual=ref<LineaDetalle|null>(null)
const origenManual=ref('')
const unidades=ref('')
const incidencia=ref<LineaDetalle|null>(null)
const notaFalta=ref('')
const procesandoManual=ref(false)
defineExpose({pendiente:()=>!!sinRespuesta.value||cola.ocupada||!!ocupado.value||procesandoManual.value||!!manual.value||!!incidencia.value})
const error = ref('')
const ocupado = ref('')
const aviso = ref<{ tipo: 'success' | 'info' | 'warn' | 'error'; texto: string } | null>(null)
const fecha = new Intl.DateTimeFormat('es-AR', { dateStyle: 'short', timeStyle: 'short', timeZone: 'America/Argentina/Buenos_Aires' })
const verFecha = (f: string | null) => (f ? fecha.format(new Date(f)) : '')
const queHacer = computed(() => (pedido.value ? accion(pedido.value, sesion.puede) : 'nada'))
const esAdministrador = computed(() => sesion.esAdministrador())
/** Quien armó no controla lo que armó, salvo el administrador (y queda registrado). */
const controlBloqueado = computed(() => controlando.value && pedido.value?.armadoPorMi === true && !esAdministrador.value)
const lineas = computed(() => (pedido.value ? lineasVisibles(pedido.value) : []))
const bulto=ref('')
const enControl=ref(false)
watch(pedido,p=>{
  const lista=p?.embalaje?.bultos
  if(!lista?.some(b=>b.codigo===bulto.value)) bulto.value=lista?.[0]?.codigo??''
},{flush:'sync'})
const esDeRed = (e: unknown) => e instanceof AxiosError && !e.response

async function cargar() {
  try {
    pedido.value = (await http.get<DetallePedido>(`/pedidos/${id.value}`)).data
    error.value = ''
  } catch (e) {
    error.value = mensajeError(e)
  }
}

/** Una acción con su botón ocupado. La respuesta trae el pedido actualizado. */
async function hacer(nombre: string, pedidoApi: () => Promise<{ data: DetallePedido }>, despues?: () => void) {
  ocupado.value = nombre
  aviso.value = null
  try {
    pedido.value = (await pedidoApi()).data
    despues?.()
  } catch (e) {
    aviso.value = { tipo: e instanceof AxiosError && e.response?.status === 409 ? 'warn' : 'error', texto: mensajeError(e) }
    if (e instanceof AxiosError && e.response?.status === 409) void cargar()
  } finally {
    ocupado.value = ''
  }
}

onMounted(cargar)

// ——— Tomar, soltar, despachar ———

const tomar = () => hacer('tomar', () => http.post(`/pedidos/${id.value}/tomar`), enfocar)
const soltar = () => hacer('soltar', () => http.post(`/pedidos/${id.value}/soltar`), () => { ubicacion.value = null })
function salidaRegistrada(p:DetallePedido) {
  pedido.value=p
  aviso.value={tipo:'success',texto:p.estado==='Despachado'?'El pedido #'+p.numero+' quedó despachado.':'Despacho actualizado.'}
}
const cerrarSinPreparar = () => hacer('cerrar', () => http.post(`/pedidos/${id.value}/cerrar`), () => {
  aviso.value = { tipo: 'success', texto: `El pedido #${pedido.value?.numero} quedó cerrado: no había nada para preparar.` }
})

/** Despachado en Tienda Nube sin registrar de dónde salió: el encargado lo cierra sin descontar, con el motivo. */
const sinDescontar = ref<{ motivo: string; error: string } | null>(null)
async function cerrarSinDescontar() {
  const s = sinDescontar.value
  if (!s) return
  if (s.motivo.trim().length < 3) { s.error = 'Escribí el motivo.'; return }
  await hacer('sinDescontar', () => http.post(`/pedidos/${id.value}/cerrar-sin-descontar`, { motivo: s.motivo.trim() }), () => {
    sinDescontar.value = null
    aviso.value = { tipo: 'success', texto: `El pedido #${pedido.value?.numero} quedó cerrado sin descontar nada del depósito.` }
  })
}

// ——— Lecturas: armar, registrar de dónde salió y controlar ———

const campo = ref<{ $el: HTMLInputElement } | null>(null)
const lectura = ref('')
const ubicacion = ref<FichaUbicacion | null>(null)
const cantidad = ref(1)
/** Una lectura que no llegó por un corte: se reintenta con el mismo identificador, que nunca la registra dos veces. */
const sinRespuesta = ref<{ texto: string; cuerpo: Record<string, unknown>; ruta: string } | null>(null)
/** Recargar por una versión nueva perdería las lecturas sin enviar o sin confirmar. */
usarTrabajoPendiente(() => cola.ocupada || sinRespuesta.value || procesandoManual.value ? 'lecturas de la pistola sin enviar o sin confirmar' : null)
/** Un código de varias variantes del pedido: elige quien embala (no es una incidencia). */
interface OpcionVariante { lineaId: string; sku: string | null; nombre: string; variante: string | null; talle: string | null; color: string | null; falta: number }
const variantes = ref<{ codigo: string; opciones: OpcionVariante[] } | null>(null)
async function elegirVariante(o: OpcionVariante) {
  const v = variantes.value
  if (!v) return
  variantes.value = null
  await controlar('elegir', { codigo: v.codigo, lineaId: o.lineaId })
}
function noEsNinguna() {
  variantes.value = null
  aviso.value = { tipo: 'info', texto: 'No se registró nada. Si el producto no es del pedido, sacalo del paquete.' }
  enfocar()
}
const escaneando = computed(() => queHacer.value === 'armar' || queHacer.value === 'registrarSalida' || queHacer.value === 'controlar')
const controlando = computed(() => queHacer.value === 'controlar')
/** En el celular, armar ocupa toda la pantalla: la barra de abajo no aparece. */
usarSinBarraInferior(() => queHacer.value === 'armar')
function datosControl(accion:string,datos:Record<string,unknown>={}) {
  return {accion,...datos,version:pedido.value?.embalaje?.version??0,bulto:bulto.value||null,idLectura:nuevoIdLectura()}
}
async function controlar(accion:string,datos:Record<string,unknown>={}) {
  if(cola.ocupada || sinRespuesta.value || enControl.value) return
  enControl.value=true
  const cuerpo=datosControl(accion,datos)
  try {
    await cola.elegir(()=>enviar(accion,`/pedidos/${id.value}/controles`,cuerpo))
  } finally {enControl.value=false; enfocar()}
}

const indicacion = computed(() => {
  if (controlando.value) return 'Escaneá cada producto del paquete, de a uno.'
  if (!ubicacion.value) return 'Escaneá la ubicación de donde sacás.'
  return `Escaneá los productos que sacás de ${ubicacion.value.codigo}.`
})

function enfocar() {
  void nextTick(() => campo.value?.$el?.focus())
}

const cola = new ColaDeLecturas(
  procesar,
  () => (sinRespuesta.value ? 'qué hacer con la lectura que no llegó' : variantes.value ? 'cuál de las variantes es' : null),
  (texto) => { aviso.value = { tipo: 'warn', texto } },
)

async function confirmarManual() {
  const l=manual.value
  const n=leerCantidad(unidades.value)
  const u=l?.ubicaciones.find(u=>u.ubicacion.id===origenManual.value)
  if(!l?.articulo || !n || !u || cola.ocupada || sinRespuesta.value || procesandoManual.value) return
  const codigo=l.articulo.codigo
  procesandoManual.value=true
  try {
    ubicacion.value=u.ubicacion
    manual.value=null
    await cola.elegir(()=>enviar(codigo,'/pedidos/'+id.value+'/retiros',{
      codigo, lineaId:l.id, manual:true, cantidad:n, ubicacionId:u.ubicacion.id, idLectura:nuevoIdLectura()
    }))
  } finally {procesandoManual.value=false; enfocar()}
}

async function informarFaltante(){
  if(!incidencia.value || !notaFalta.value.trim() || ocupado.value) return
  const cuerpo={lineaId:incidencia.value.id,nota:notaFalta.value.trim()}
  incidencia.value=null
  await hacer('faltante',()=>http.post('/pedidos/'+id.value+'/faltante',cuerpo))
}

function leer() {
  const texto = limpiarLectura(lectura.value)
  lectura.value = ''
  void cola.leer(texto)
}

async function procesar(texto: string): Promise<ResultadoLectura> {
  const escrita = cantidadEscrita(texto)
  if (escrita !== null && !controlando.value) {
    cantidad.value = escrita
    aviso.value = { tipo: 'info', texto: `El próximo producto va por ${verCantidad(escrita)}.` }
    return 'bien'
  }
  if (controlando.value) return enviar(texto, `/pedidos/${id.value}/controles`, datosControl('leer',{codigo:texto}))
  try {
    const { data } = await conReintentos(() => http.get<Lectura>('/stock/lectura', { params: { codigo: texto } }), esDeRed)
    if (data.tipo === 'ubicacion') {
      ubicacion.value = data.ubicacion
      aviso.value = { tipo: 'info', texto: `${data.ubicacion.codigo}: ${data.ubicacion.descripcion}.` }
      return 'bien'
    }
    if (data.tipo !== 'articulo') { aviso.value = { tipo: data.tipo === 'nada' ? 'error' : 'warn', texto: data.mensaje }; return 'mal' }
  } catch (e) {
    aviso.value = { tipo: 'error', texto: mensajeError(e) }
    return 'mal'
  }
  if (!ubicacion.value) { aviso.value = { tipo: 'warn', texto: 'Primero escaneá la ubicación de donde sacás.' }; return 'mal' }
  return enviar(texto, `/pedidos/${id.value}/retiros`, { ubicacionId: ubicacion.value.id, codigo: texto, cantidad: cantidad.value, idLectura: nuevoIdLectura() })
}

async function enviar(texto: string, rutaApi: string, cuerpo: Record<string, unknown>): Promise<ResultadoLectura> {
  try {
    const { data } = await conReintentos(() => http.post(rutaApi, cuerpo), esDeRed)
    const antes = pedido.value
    pedido.value = 'pedido' in data ? data.pedido : data
    if(cuerpo.accion==='nuevo') bulto.value=pedido.value?.embalaje?.bultos.at(-1)?.codigo??''
    cantidad.value = 1
    aviso.value = { tipo: 'success', texto: resumenLectura(texto, cuerpo, antes) }
    return 'bien'
  } catch (e) {
    if (esDeRed(e)) {
      sinRespuesta.value = { texto, cuerpo, ruta: rutaApi }
      aviso.value = { tipo: 'error', texto: `No hay conexión: no se sabe si quedó registrado «${texto}».` }
      return 'eleccion'
    }
    if (e instanceof AxiosError && e.response?.data?.motivo === 'elegirVariante') {
      variantes.value = e.response.data.detalle
      aviso.value = { tipo: 'info', texto: mensajeError(e) }
      return 'eleccion'
    }
    // Frena: el producto no es del pedido, ya está todo, o lo tomó otro.
    aviso.value = { tipo: e instanceof AxiosError && e.response?.status === 409 ? 'warn' : 'error', texto: mensajeError(e) }
    if (e instanceof AxiosError && e.response?.data?.motivo && (cuerpo.accion || ['tomado', 'sinTomar', 'estado', 'cancelado', 'cambio'].includes(e.response.data.motivo))) await cargar()
    return 'mal'
  }
}

/** Qué cambió con la lectura, con el nombre y la variante del pedido (no el código de barras escaneado). */
function resumenLectura(texto: string, cuerpo: Record<string, unknown>, antes: DetallePedido | null): string {
  const p = pedido.value!
  const previa = (id: string) => antes?.lineas.find(x => x.id === id)
  const nombre = (l: LineaDetalle) => nombreLinea(l)
  if (!('ubicacionId' in cuerpo)) {
    if (p.estado === 'Controlado') return 'Embalado y pendiente de despacho.'
    if(cuerpo.accion!=='leer' && cuerpo.accion!=='elegir') return 'Embalaje actualizado.'
    const l = p.lineas.find(x => x.controlado !== (previa(x.id)?.controlado ?? 0))
    return l ? `${nombre(l)} está bien: ${verCantidad(l.controlado)} de ${verCantidad(l.requerido)}.` : `«${texto}» está bien.`
  }
  if (p.estado === 'Despachado' && antes?.salioSinRegistrar && !p.salioSinRegistrar) return 'Listo: quedó registrado de dónde salió el pedido.'
  if (p.estado === 'Armado') return 'Pedido armado. Listo para el control de embalaje.'
  const l = p.lineas.find(x => x.retirado !== (previa(x.id)?.retirado ?? 0))
  return `Sacaste ${verCantidad(Number(cuerpo.cantidad))} × ${l ? nombre(l) : texto} de ${ubicacion.value?.codigo}.`
}

async function reintentar() {
  const r = sinRespuesta.value
  if (!r) return
  sinRespuesta.value = null
  await cola.elegir(() => enviar(r.texto, r.ruta, r.cuerpo))
  enfocar()
}

function descartar() {
  sinRespuesta.value = null
  aviso.value = { tipo: 'info', texto: 'Se descartó la lectura: revisá en la lista si quedó registrada antes de volver a escanear.' }
  void cargar()
  enfocar()
}

// ——— Devolver lo que sobra ———

const devolviendo = ref<LineaDetalle | null>(null)
const devolucion = ref({ ubicacion: '', cantidad: '', idLectura: '' })
const errorDevolucion = ref('')

function abrirDevolucion(l: LineaDetalle) {
  devolviendo.value = l
  devolucion.value = { ubicacion: '', cantidad: verCantidad(sobraDelDeposito(l)), idLectura: nuevoIdLectura() }
  errorDevolucion.value = ''
}

async function devolver() {
  const l = devolviendo.value
  if (!l) return
  const n = leerCantidad(devolucion.value.cantidad)
  if (n === null) { errorDevolucion.value = 'La cantidad no es válida.'; return }
  ocupado.value = 'devolver'
  errorDevolucion.value = ''
  try {
    const { data } = await http.get<Lectura>('/stock/lectura', { params: { codigo: limpiarLectura(devolucion.value.ubicacion) } })
    if (data.tipo !== 'ubicacion') { errorDevolucion.value = 'mensaje' in data ? data.mensaje : 'Eso no es una ubicación.'; return }
    const r = await conReintentos(() => http.post(`/pedidos/${id.value}/devoluciones`, { lineaId: l.id, ubicacionId: data.ubicacion.id, cantidad: n, idLectura: devolucion.value.idLectura }), esDeRed)
    pedido.value = r.data.pedido
    aviso.value = { tipo: 'success', texto: `Devolviste ${verCantidad(n)} × ${nombreLinea(l)} a ${data.ubicacion.codigo}.` }
    devolviendo.value = null
  } catch (e) {
    errorDevolucion.value = mensajeError(e)
  } finally {
    ocupado.value = ''
  }
}

// ——— Lo que sale del local (productos marcados Local) ———

const delLocal = ref<{ linea: LineaDetalle; modo: AccionLocal; cantidad: string; propuesta: string; idLectura: string } | null>(null)
/** La línea como está ahora: si se abrió mientras volvía la lectura anterior, muestra lo que de verdad falta. */
const lineaLocal = computed(() => delLocal.value && (pedido.value?.lineas.find(x => x.id === delLocal.value!.linea.id) ?? delLocal.value.linea))
const propuestaLocal = (l: LineaDetalle, modo: AccionLocal) =>
  verCantidad(modo === 'sale' ? l.falta : modo === 'volver' ? Math.min(l.sobra, l.delLocal ?? 0) : l.delLocal ?? 0)
// Si cambió lo que falta y la persona no tocó la cantidad, se ajusta la propuesta.
watch(() => lineaLocal.value && propuestaLocal(lineaLocal.value, delLocal.value!.modo), nueva => {
  const d = delLocal.value
  if (!d || !nueva || nueva === d.propuesta) return
  if (d.cantidad === d.propuesta) d.cantidad = nueva
  d.propuesta = nueva
})
const errorLocal = ref('')
const titulosLocal: Record<AccionLocal, string> = { sale: 'Sale del local', volver: 'Volvió al local', deshacer: 'Deshacer la salida del local' }

function abrirLocal(l: LineaDetalle, modo: AccionLocal) {
  const propuesta = propuestaLocal(l, modo)
  // El identificador es de esta vez: un reintento (se cortó el wifi) no lo cuenta dos veces.
  delLocal.value = { linea: l, modo, cantidad: propuesta, propuesta, idLectura: nuevoIdLectura() }
  errorLocal.value = ''
}

async function confirmarLocal() {
  const d = delLocal.value
  if (!d) return
  const n = leerCantidad(d.cantidad)
  if (n === null || n <= 0) { errorLocal.value = 'La cantidad no es válida.'; return }
  ocupado.value = 'local'
  errorLocal.value = ''
  try {
    const r = await conReintentos(() => http.post(`/pedidos/${id.value}/lineas/${d.linea.id}/local`,
      { cantidad: n, idLectura: d.idLectura, volver: d.modo !== 'sale' }), esDeRed)
    pedido.value = r.data.pedido
    const nombre = nombreLinea(d.linea)
    const texto = d.modo === 'sale' ? `Salió del local ${verCantidad(n)} × ${nombre}.`
      : d.modo === 'volver' ? `Volvió al local ${verCantidad(n)} × ${nombre}.` : `Se deshizo la salida del local de ${verCantidad(n)} × ${nombre}.`
    aviso.value = r.data.aviso ? { tipo: 'warn', texto: `${texto} ${r.data.aviso}` } : { tipo: 'success', texto }
    delLocal.value = null
  } catch (e) {
    errorLocal.value = mensajeError(e)
  } finally {
    ocupado.value = ''
  }
}

// ——— Elegir el artículo de un producto sin emparejar o de un kit ———

interface Candidato { id: string; codigo: string; nombre: string; talle: string | null; color: string | null; stock: number | null }
const eligiendo = ref<LineaDetalle | null>(null)
const buscar = ref('')
const candidatos = ref<Candidato[]>([])
const errorEleccion = ref('')

function abrirEleccion(l: LineaDetalle) {
  eligiendo.value = l
  buscar.value = l.sku ?? ''
  candidatos.value = []
  errorEleccion.value = ''
  if (buscar.value) void buscarCandidatos()
}

async function buscarCandidatos() {
  errorEleccion.value = ''
  try {
    candidatos.value = (await http.get<{ articulos: Candidato[] }>('/productos', { params: { buscar: buscar.value.trim() || undefined } })).data.articulos
  } catch (e) {
    errorEleccion.value = mensajeError(e)
  }
}

async function elegir(cuerpo: { articuloId?: string; noSeArma?: boolean }) {
  const l = eligiendo.value
  if (!l) return
  ocupado.value = 'elegir'
  errorEleccion.value = ''
  try {
    pedido.value = (await http.put<DetallePedido>(`/pedidos/${id.value}/lineas/${l.id}/articulo`, cuerpo)).data
    eligiendo.value = null
    aviso.value = { tipo: 'success', texto: l.idVariante ? 'Listo. Se recuerda para los próximos pedidos con esa variante.' : 'Listo.' }
  } catch (e) {
    errorEleccion.value = mensajeError(e)
  } finally {
    ocupado.value = ''
  }
}

// ——— En el 3D ———

const documento = ref<Documento | null>(null)
const viendo3D = ref(false)
const resaltados = computed(() => (pedido.value ? ubicacionesPendientes(pedido.value) : []))

async function ver3D() {
  try {
    const plantaId=pisoPicking.value || sugerida.value?.ubicacion.plantaId || pedido.value?.lineas.find(l=>l.falta>0 && l.ubicaciones.length)?.ubicaciones[0]?.ubicacion.plantaId
    const { data } = await http.get('/deposito',{params:{plantaId}})
    if (!data.plano) { aviso.value = { tipo: 'warn', texto: 'Todavía no hay un plano guardado.' }; return }
    documento.value = data
    viendo3D.value = true
  } catch (e) {
    aviso.value = { tipo: 'error', texto: mensajeError(e) }
  }
}

// Mientras se arma, el pedido se refresca cada tanto (si lo cambian en la tienda, se ve).
const sondeo = window.setInterval(() => { if (!ocupado.value && !cola.ocupada && !sinRespuesta.value) void cargar() }, 60000)
onBeforeUnmount(() => window.clearInterval(sondeo))

const estadoLinea = (l: LineaDetalle) =>
  l.estado === 'SinEmparejar' ? { texto: 'Sin emparejar', tipo: 'warn' as const }
  : l.estado === 'Kit' ? { texto: 'Kit: revisar a mano', tipo: 'warn' as const }
  : l.estado === 'NoSeArma' ? { texto: 'No sale del depósito', tipo: 'secondary' as const }
  : l.articulo?.noSeGuarda ? { texto: 'No se guarda', tipo: 'secondary' as const }
  : null
</script>

<template>
  <p v-if="!pedidoId" class="volver"><RouterLink to="/pedidos">← Pedidos</RouterLink></p>
  <Dialog :visible="!!manual" modal header="Confirmar retiro manual" @update:visible="manual=null" :style="{width:'26rem',maxWidth:'95vw'}">
    <form v-if="manual?.articulo" class="manual" @submit.prevent="confirmarManual">
      <strong>#{{pedido?.numero}} · {{nombreCompleto(manual.articulo)}}</strong>
      <span v-if="manual.variante">{{manual.variante}}</span>
      <select v-model="origenManual" required aria-label="Ubicación de retiro">
        <option value="">Elegí ubicación</option>
        <option v-for="u in manual.ubicaciones.filter(x=>!pisoPicking||x.ubicacion.plantaId===pisoPicking)" :key="u.ubicacion.id" :value="u.ubicacion.id" :disabled="!u.disponible">{{u.ubicacion.codigo}} · {{verCantidad(u.disponible??0)}} disponibles</option>
      </select>
      <InputText v-model="unidades" inputmode="decimal" aria-label="Cantidad a retirar" placeholder="Cantidad a retirar"/>
      <Button type="submit" label="Confirmar retiro" :disabled="!origenManual || !leerCantidad(unidades) || procesandoManual"/>
    </form>
  </Dialog>
  <Dialog :visible="!!incidencia" modal header="Informar faltante" @update:visible="incidencia=null" :style="{width:'26rem',maxWidth:'95vw'}">
    <form v-if="incidencia" class="manual" @submit.prevent="informarFaltante">
      <strong>#{{pedido?.numero}} · {{nombreLinea(incidencia)}} · Pendiente {{verCantidad(incidencia.falta)}}</strong>
      <textarea v-model="notaFalta" maxlength="300" placeholder="Ubicación, cantidad faltante y motivo" required/>
      <Button type="submit" label="Registrar sin descontar stock" :disabled="!notaFalta.trim()"/>
    </form>
  </Dialog>
  <Message v-if="error" severity="error">{{ error }}</Message>
  <p v-if="!pedido && !error" class="nota">Cargando…</p>

  <template v-if="pedido">
    <div class="encabezado">
      <div>
        <h1>Pedido #{{ pedido.numero }}</h1>
        <small v-if="pedido.inicioPicking">Inicio {{verFecha(pedido.inicioPicking)}} · {{pedido.armandoPor || pedido.armadoPor || 'Sin asignar'}} · {{pedido.armadoEn?'Armado':'Actividad'}} {{verFecha(pedido.armadoEn??pedido.ultimaActividad??null)}}</small>
        <p class="nota">
          <span data-prueba="estado">{{ pedido.despacho?.parcial ? 'Parcialmente despachado' : textoEstado(pedido.estado) }}</span> · <span data-prueba="entrega">{{ textoEntrega(pedido) }}</span><template v-if="pedido.traidoPor"> · traído a mano por {{ pedido.traidoPor }}</template>
          <template v-if="pedido.comprador"> · {{ pedido.comprador }}</template>
          · pagado {{ verFecha(pedido.pagadoEn ?? pedido.creadoEnTienda) }}
        </p>
      </div>
      <Button label="Ver en 3D" icon="pi pi-box" outlined :disabled="!resaltados.length" @click="ver3D" />
    </div>
    <div class="marcas">
      <Tag v-for="m in marcas({ ...pedido, productos: 0, porResolver: pedido.lineas.filter(porResolver).length })" :key="m.texto" :severity="m.tipo" :value="m.texto" />
    </div>

    <Message v-if="pedido.cancelado" severity="error">
      Se canceló en Tienda Nube.<template v-if="pedido.hayQueDevolver"> Lo que ya se sacó tiene que volver: tocá «Devolver» (a una ubicación) o «Volvió al local» en cada producto.</template>
    </Message>
    <Message v-else-if="pedido.hayQueDevolver" severity="warn">El pedido cambió en Tienda Nube después de sacar mercadería: devolvé lo que sobra a una ubicación, o confirmá que volvió al local.</Message>
    <dl class="dos-estados" data-prueba="estados">
      <div><dt>MoroRack</dt><dd data-prueba="estado-mororack">{{ textoEstado(pedido.estado) }} <small v-if="pedido.estadoDesde">· desde {{ verFecha(pedido.estadoDesde) }} ({{ hace(pedido.estadoDesde) }})</small></dd></div>
      <div><dt>Tienda Nube</dt><dd data-prueba="estado-tienda">{{ pedido.cancelado ? 'Cancelado' : textoEnvioTienda(pedido.envioTienda) }} <small v-if="pedido.envioTiendaDesde">· desde {{ verFecha(pedido.envioTiendaDesde) }} ({{ hace(pedido.envioTiendaDesde) }})</small></dd></div>
    </dl>
    <Message v-if="pedido.salioSinRegistrar" severity="error" data-prueba="sin-registrar">
      Tienda Nube ya lo {{ pedido.envioTienda === 'delivered' ? 'entregó' : 'despachó' }}, pero en MoroRack no se registró de dónde salió.
      Escaneá de qué ubicación salió cada producto, o tocá «Sale del local». No se descuenta solo.
    </Message>
    <section v-if="pedido.salioSinRegistrar && sesion.puede('pedidos.cerrarsindescontar')" class="panel" data-prueba="panel-sin-descontar">
      <Button v-if="!sinDescontar" label="Cerrar sin descontar" severity="secondary" outlined data-prueba="cerrar-sin-descontar" @click="sinDescontar = { motivo: '', error: '' }" />
      <form v-else class="formulario" @submit.prevent="cerrarSinDescontar">
        <label for="motivo-sin-descontar">¿Por qué no se registra de dónde salió? No se descuenta nada del depósito y queda en la auditoría.</label>
        <InputText id="motivo-sin-descontar" v-model="sinDescontar.motivo" maxlength="300" fluid autocomplete="off" placeholder="Por ejemplo: salió del local" />
        <Message v-if="sinDescontar.error" severity="error">{{ sinDescontar.error }}</Message>
        <div class="acciones">
          <Button type="submit" label="Cerrar sin descontar" :loading="ocupado === 'sinDescontar'" data-prueba="confirmar-sin-descontar" />
          <Button type="button" label="Cancelar" text @click="sinDescontar = null" />
        </div>
      </form>
    </section>

    <section v-if="queHacer === 'tomar'" class="panel">
      <p v-if="pedido.armandoPor" class="ayuda">Lo está armando {{ pedido.armandoPor }}.</p>
      <div class="acciones">
        <Button v-if="!pedido.armandoPor" label="Armar este pedido" icon="pi pi-play" :loading="ocupado === 'tomar'" @click="tomar" />
        <Button v-if="pedido.armandoPor && sesion.puede('pedidos.emparejar')" label="Liberarlo" severity="secondary" :loading="ocupado === 'soltar'" @click="soltar" />
      </div>
    </section>

    <section v-if="queHacer === 'cerrar'" class="panel" data-prueba="nada-para-preparar">
      <p class="ayuda">Nada para preparar: no hay nada que sacar del depósito (por ejemplo, sólo tiene el envío). No pasa solo a armado: cerralo si está bien.</p>
      <Button label="Cerrar el pedido" icon="pi pi-check" :loading="ocupado === 'cerrar'" data-prueba="cerrar" @click="cerrarSinPreparar" />
    </section>
    <Message v-else-if="pedido.nadaParaPreparar" severity="info">Nada para preparar: lo cierra el encargado.</Message>

    <p v-if="controlBloqueado" class="ayuda" data-prueba="quien-armo">Lo armaste vos: lo tiene que controlar otra persona.</p>
    <ControlEmbalaje v-if="pedido.embalaje && ((controlando && !controlBloqueado) || pedido.estado==='Controlado')" v-model="bulto" :pedido="pedido" :fotos="fotos"
      :bloqueado="enControl || !!sinRespuesta" @accion="controlar" />
    <section v-if="escaneando && !controlBloqueado" class="panel lector" :class="{ control: controlando }">
      <p v-if="controlando && pedido.embalaje?.pausado">Embalaje pausado. Reanudá para continuar.</p>
      <template v-else>
        <Message v-if="controlando && pedido.armadoPorMi" severity="warn" data-prueba="quien-armo">Lo armaste vos. Como sos administrador podés controlarlo, y queda registrado.</Message>
        <div v-if="!controlando" class="lugares">
          <span class="lugar" :class="{ vacio: !ubicacion }"><small>Sacás de</small><b>{{ ubicacion?.codigo ?? '—' }}</b></span>
          <span v-if="cantidad !== 1" class="lugar"><small>Próximo</small><b>× {{ verCantidad(cantidad) }}</b></span>
        </div>
        <label for="p-lectura" class="indicacion">{{ indicacion }}</label>
        <p v-if="!controlando && sugerida && !pedidoId" class="ayuda">Siguiente sugerida · {{sugerida.ubicacion.codigo}} · {{sugerida.producto}} × {{verCantidad(sugerida.reservado!)}}</p>
        <InputText id="p-lectura" ref="campo" v-model="lectura" placeholder="Escaneá o escribí y Enter" autocomplete="off" autocapitalize="characters" enterkeyhint="go"
          fluid :disabled="!!sinRespuesta" @keydown.enter.prevent="leer" />
        <small v-if="!controlando" class="ayuda">Para sacar varios iguales, escribí «*3» antes del producto.</small>
      </template>
      <Message v-if="aviso" :severity="aviso.tipo" class="aviso" data-prueba="aviso">{{ aviso.texto }}</Message>
      <div v-if="variantes" class="variantes" data-prueba="elegir-variante">
        <Button v-for="o in variantes.opciones" :key="o.lineaId" severity="secondary" :data-linea="o.lineaId" :disabled="enControl"
          :label="([o.talle && `Talle ${o.talle}`, o.color].filter(Boolean).join(' · ') || o.variante || o.nombre) + ` (faltan ${verCantidad(o.falta)})`" @click="elegirVariante(o)" />
        <Button label="No es ninguna" severity="secondary" text @click="noEsNinguna" />
      </div>
      <div v-if="sinRespuesta" class="acciones">
        <Button label="Reintentar" @click="reintentar" />
        <Button label="Descartar" severity="secondary" text @click="descartar" />
      </div>
      <div v-if="queHacer === 'armar'" class="acciones">
        <Button label="Dejar de armar" severity="secondary" text :loading="ocupado === 'soltar'" @click="soltar" />
      </div>
    </section>
    <Message v-else-if="aviso" :severity="aviso.tipo" class="aviso" data-prueba="aviso">{{ aviso.texto }}</Message>

    <!-- Dónde está cada producto: también antes de tomarlo. Va debajo del campo de lectura y no le saca el foco. -->
    <SelectorPlanta pedidos v-model="pisoPicking"/>
    <MinimapaPedido :planta="pisoPicking" v-if="!pedido.cancelado && (pedido.estado === 'PorPreparar' || pedido.estado === 'Armando' || pedido.salioSinRegistrar)"
      :pedido="pedido" @reenfocar="escaneando && enfocar()" />

    <!-- Quién controló, y si era quien lo armó (sólo puede el administrador): queda registrado y se ve antes del despacho. -->
    <p v-if="pedido.controladoPor && (pedido.estado === 'Controlado' || pedido.estado === 'Despachado')" class="ayuda" data-prueba="controlado-por">
      Controlado por {{ pedido.controladoPor }}{{ pedido.controloQuienArmo ? ' (lo había armado la misma persona: quedó registrado)' : '' }}.
    </p>
    <DespachoPedidos v-if="pedido.despacho" :pedidos="[pedido]" individual @actualizado="salidaRegistrada" @recargar="cargar"/>
    <p v-else-if="pedido.estado==='Controlado'">Falta validar los bultos para despachar.</p>

    <ul class="lineas">
      <li v-for="l in lineas" :key="l.id" :class="{ completa: l.falta === 0 && l.requerido > 0, fuera: !l.vigente }" :data-sku="l.sku ?? ''">
        <div class="producto con-foto">
          <FotoProducto :url="fotos[l.id] ?? null" :nombre="l.nombre" />
          <div class="texto">
          <strong>{{ l.nombre }}</strong>
          <small v-if="l.variante">{{ l.variante }}</small>
          <small v-if="!l.vigente">Ya no está en el pedido.</small>
          <span v-if="estadoLinea(l)" class="estado"><Tag :severity="estadoLinea(l)!.tipo" :value="estadoLinea(l)!.texto" /> <small v-if="l.motivo">{{ l.motivo }}</small></span>
          <span v-if="l.articulo" class="ayuda">Dux: {{ nombreCompleto(l.articulo) }}</span>
          <small v-if="l.faltante">Faltante informado · {{l.faltante}}</small>
          <small v-if="l.requerido>0 && !pedido.cancelado && !pedido.salioSinRegistrar && pedido.estado!=='Despachado'">
            Reservado {{verCantidad(reservado(l))}} · Por extraer {{verCantidad(l.falta)}} · Extraído pendiente de despacho {{verCantidad(Math.min(l.requerido,l.retirado))}}
          </small>
          </div>
        </div>
        <div class="cantidades">
          <span><small>Pide</small><b>{{ verCantidad(l.cantidad) }}</b></span>
          <span v-if="l.requerido > 0 || l.retirado"><small>Sacado</small><b>{{ verCantidad(l.retirado) }}</b></span>
          <span v-if="pedido.estado === 'Armado' || pedido.estado === 'Controlado'"><small>Controlado</small><b>{{ verCantidad(l.controlado) }}</b></span>
        </div>
        <div class="donde">
          <template v-if="l.articulo && l.requerido > 0 && l.falta > 0">
            <span v-for="u in l.ubicaciones" :key="u.ubicacion.id" class="ubicacion"><b>{{ u.ubicacion.codigo }}</b> <small>{{ verCantidad(u.cantidad) }} · disponible {{verCantidad(u.disponible??0)}} · reservado {{verCantidad(u.reservado??0)}}</small></span>
            <template v-if="queHacer==='armar' && !sinRespuesta">
              <Button v-if="l.ubicaciones.some(u=>u.disponible)" label="Retiro manual" size="small" outlined @click="manual=l;origenManual='';unidades=''"/>
              <Button label="Informar faltante" size="small" text @click="incidencia=l;notaFalta=''"/>
            </template>
            <span v-if="l.local" class="ubicacion local" data-prueba="local">{{ textoLocal(l.local) }}</span>
            <span v-else-if="!l.ubicaciones.length" class="ubicacion sin">Sin ubicar <small>Dux: {{ l.articulo.stockDux === null ? 's/d' : verCantidad(l.articulo.stockDux) }}</small></span>
          </template>
          <span v-if="(l.delLocal ?? 0) > 0" class="ubicacion local" data-prueba="del-local">Salió del local: {{ verCantidad(l.delLocal!) }}</span>
          <Button v-for="a in accionesLocal(pedido, l, sesion.puede)" :key="a" :label="a === 'volver' ? `Volvió al local ${verCantidad(Math.min(l.sobra, l.delLocal ?? 0))}` : titulosLocal[a]"
            size="small" :severity="a === 'sale' ? undefined : a === 'volver' ? 'warn' : 'secondary'" :outlined="a === 'sale'" :text="a === 'deshacer'"
            :data-prueba="`local-${a}`" :disabled="!!sinRespuesta" @click="abrirLocal(l, a)" />
          <Button v-if="porResolver(l) && sesion.puede('pedidos.emparejar') && !pedido.cancelado" label="Elegir artículo" size="small" @click="abrirEleccion(l)" />
          <Button v-if="sobraDelDeposito(l) > 0 && sesion.puede('pedidos.armar')" :label="`Devolver ${verCantidad(sobraDelDeposito(l))}`" size="small" severity="warn" @click="abrirDevolucion(l)" />
        </div>
      </li>
    </ul>

    <p v-if="pedido.armadoPor" class="nota historia">
      Armado por {{ pedido.armadoPor }} ({{ verFecha(pedido.armadoEn) }})
      <template v-if="pedido.controladoPor"> · controlado por {{ pedido.controladoPor }} ({{ verFecha(pedido.controladoEn) }})</template>
      <template v-if="pedido.despachadoPor"> · despachado por {{ pedido.despachadoPor }} ({{ verFecha(pedido.despachadoEn) }})</template>
    </p>
  </template>

  <Dialog :visible="!!delLocal" modal :header="delLocal ? titulosLocal[delLocal.modo] : ''" :style="{ width: '26rem', maxWidth: '96vw' }" @update:visible="delLocal = null">
    <form v-if="delLocal && lineaLocal" class="formulario" data-prueba="dialogo-local" @submit.prevent="confirmarLocal">
      <p class="ayuda">
        {{ nombreLinea(lineaLocal) }}:
        <template v-if="delLocal.modo === 'sale'">faltan {{ verCantidad(lineaLocal.falta) }}. {{ textoLocal(lineaLocal.local) }}. No se descuenta de ninguna ubicación del depósito.</template>
        <template v-else-if="delLocal.modo === 'volver'">sobran {{ verCantidad(lineaLocal.sobra) }}. Confirmá que volvió al local.</template>
        <template v-else>salieron {{ verCantidad(lineaLocal.delLocal ?? 0) }} del local. Se puede deshacer porque todavía no se controló.</template>
      </p>
      <div class="campo">
        <label for="l-cantidad">Cantidad</label>
        <InputText id="l-cantidad" v-model="delLocal.cantidad" inputmode="decimal" autocomplete="off" required fluid autofocus />
      </div>
      <Message v-if="errorLocal" severity="error">{{ errorLocal }}</Message>
      <div class="acciones"><Button type="submit" :label="delLocal.modo === 'sale' ? 'Salió del local' : delLocal.modo === 'volver' ? 'Volvió al local' : 'Deshacer'" :loading="ocupado === 'local'" /></div>
    </form>
  </Dialog>

  <Dialog :visible="!!devolviendo" modal header="Devolver a una ubicación" :style="{ width: '26rem', maxWidth: '96vw' }" @update:visible="devolviendo = null">
    <form v-if="devolviendo" class="formulario" @submit.prevent="devolver">
      <p class="ayuda">{{ nombreLinea(devolviendo) }}: sobran {{ verCantidad(sobraDelDeposito(devolviendo)) }} del depósito.</p>
      <div class="campo">
        <label for="d-ubicacion">Ubicación</label>
        <InputText id="d-ubicacion" v-model="devolucion.ubicacion" autocomplete="off" autocapitalize="characters" required fluid autofocus />
      </div>
      <div class="campo">
        <label for="d-cantidad">Cantidad</label>
        <InputText id="d-cantidad" v-model="devolucion.cantidad" inputmode="decimal" autocomplete="off" required fluid />
      </div>
      <Message v-if="errorDevolucion" severity="error">{{ errorDevolucion }}</Message>
      <div class="acciones"><Button type="submit" label="Devolver" :loading="ocupado === 'devolver'" /></div>
    </form>
  </Dialog>

  <Dialog :visible="!!eligiendo" modal header="Elegir el artículo de Dux" :style="{ width: '38rem', maxWidth: '96vw' }" @update:visible="eligiendo = null">
    <template v-if="eligiendo">
      <p class="ayuda">{{ eligiendo.sku ?? 'Sin SKU' }} · {{ eligiendo.nombre }}<template v-if="eligiendo.variante"> · {{ eligiendo.variante }}</template></p>
      <form class="buscar" @submit.prevent="buscarCandidatos">
        <InputText v-model="buscar" placeholder="Código, nombre, talle o color" aria-label="Buscar artículo" fluid />
        <Button type="submit" label="Buscar" severity="secondary" />
      </form>
      <Message v-if="errorEleccion" severity="error">{{ errorEleccion }}</Message>
      <ul class="candidatos">
        <li v-for="c in candidatos" :key="c.id">
          <button type="button" :disabled="ocupado === 'elegir'" @click="elegir({ articuloId: c.id })">
            <strong>{{ c.codigo }}</strong> {{ [c.talle, c.color].filter(Boolean).join(' · ') }}
            <small>{{ c.nombre }} · stock Dux {{ c.stock === null ? 's/d' : verCantidad(c.stock) }}</small>
          </button>
        </li>
      </ul>
      <p v-if="eligiendo.idVariante" class="ayuda">Lo que elijas se recuerda para esta variante en los próximos pedidos.</p>
      <div class="acciones"><Button label="No sale del depósito" severity="secondary" text :loading="ocupado === 'elegir'" @click="elegir({ noSeArma: true })" /></div>
    </template>
  </Dialog>

  <Dialog v-model:visible="viendo3D" modal :header="resaltados.join(', ')" class="dialogo3d" :style="{ width: '64rem', maxWidth: '98vw' }">
    <div class="marco3d"><Vista3D v-if="documento && viendo3D" :documento="documento" :resaltados="resaltados" /></div>
  </Dialog>
</template>

<style scoped>
.dos-estados { display: flex; flex-wrap: wrap; gap: .25rem 1.5rem; margin: .5rem 0; }
.dos-estados div { display: flex; gap: .4rem; align-items: baseline; }
.dos-estados dt { font-weight: 600; }
.dos-estados dd { margin: 0; }
.dos-estados small { color: var(--texto-suave, #666); }
.manual {display:grid;gap:.75rem}
.manual select,.manual textarea {font:inherit;padding:.7rem;border:1px solid var(--linea);border-radius:6px;width:100%;min-width:0}
.volver { margin: 0 0 .5rem; }
.volver a { color: var(--acento); }
.marcas { display: flex; flex-wrap: wrap; gap: .35rem; margin-bottom: .75rem; }
.panel { display: grid; gap: .6rem; margin: 1rem 0; padding: 1rem; background: #fff; border: 1px solid var(--linea); border-radius: 8px; }
.lector :deep(input) { font-size: 1.2rem; padding: .7rem .8rem; }
.lector.control { border-left: 4px solid #3a7be8; }
.indicacion { font-weight: 600; }
.lugares { display: flex; flex-wrap: wrap; gap: .5rem; }
.lugar { display: grid; padding: .35rem .7rem; border-radius: 6px; background: #fdf4ec; border-left: 4px solid #e8873a; line-height: 1.2; }
.lugar small { color: var(--suave); font-size: var(--letra-min); }
.lugar b { font-size: 1.15rem; }
.lugar.vacio { background: #f1efe8; border-left-color: var(--linea); }
.ayuda { color: var(--suave); margin: 0; }
.aviso { margin: 0; }
.acciones { display: flex; flex-wrap: wrap; align-items: center; gap: .5rem 1rem; }
.variantes { display: flex; flex-wrap: wrap; gap: .5rem; }
.lineas { list-style: none; margin: 1rem 0 0; padding: 0; border-top: 1px solid var(--linea); }
.lineas li { display: grid; grid-template-columns: minmax(0, 1fr) auto minmax(12rem, 22rem); gap: .5rem 1.25rem; align-items: start; padding: .75rem 0; border-bottom: 1px solid var(--linea); }
.lineas li.completa .producto strong { text-decoration: line-through; color: var(--suave); }
.lineas li.fuera { opacity: .75; }
.producto.con-foto { display: flex; gap: .75rem; align-items: start; }
.producto.con-foto > .texto { display: grid; gap: .1rem; min-width: 0; }
.producto { display: grid; gap: .1rem; min-width: 0; overflow-wrap: anywhere; }
.producto strong { font-size: 1.1rem; }
.producto small { color: var(--suave); }
.estado { display: flex; flex-wrap: wrap; align-items: center; gap: .4rem; }
.cantidades { display: flex; gap: 1rem; }
.cantidades span { display: grid; text-align: right; line-height: 1.2; }
.cantidades small { color: var(--suave); font-size: var(--letra-min); }
.cantidades b { font-size: 1.25rem; font-variant-numeric: tabular-nums; }
.donde { display: flex; flex-wrap: wrap; gap: .4rem; align-items: center; justify-content: end; }
.ubicacion { padding: .2rem .55rem; border-radius: 6px; background: #fdf4ec; border-left: 4px solid #e8873a; white-space: nowrap; }
.ubicacion small { color: var(--suave); }
.ubicacion.sin { background: #f1efe8; border-left-color: #b33; }
.ubicacion.local { background: #fbf3df; border-left-color: #9e7b2f; }
.historia { margin-top: 1rem; }
.buscar { display: flex; gap: .5rem; margin-bottom: .75rem; }
.candidatos { list-style: none; margin: 0 0 .75rem; padding: 0; max-height: 50vh; overflow: auto; }
.candidatos button { display: grid; width: 100%; text-align: left; font: inherit; padding: .5rem .6rem; border: 0; border-bottom: 1px solid var(--linea); background: none; cursor: pointer; color: inherit; }
.candidatos button:hover { background: #fdf4ec; }
.candidatos small { color: var(--suave); }
.marco3d { height: min(70vh, 40rem); }
@media (max-width: 52rem) {
  .lineas li { grid-template-columns: minmax(0, 1fr) auto; }
  .donde { grid-column: 1 / -1; justify-content: start; }
}
@media (max-width: 40rem) { .marco3d { height: 75vh; } }
</style>
