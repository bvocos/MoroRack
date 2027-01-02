<script setup lang="ts">
import { plantaActual } from '@/deposito/plantas'
import Plantas from '@/deposito/Plantas.vue'
const plantaId=plantaActual()
let pasilloLibre=1
import { errorCambio, espacioMueble, perimetro, preparar, type Espacio } from '@/deposito/perimetro'
import Ocupacion from '@/deposito/Ocupacion.vue'
import type { Medidas } from '@/deposito/ocupacion'
import EquipoMesa from '@/deposito/EquipoMesa.vue'
import { agrupar, integrantes, trasladar } from '@/deposito/estaciones'
import { mover, ubicar, AJUSTE_METROS, type PreviaMovimiento } from '@/deposito/movimiento'
import { shallowRef, computed, defineAsyncComponent, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue'
import { onBeforeRouteLeave, useRouter } from 'vue-router'
import { AxiosError } from 'axios'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import ContextMenu from 'primevue/contextmenu'
import { nextTick } from 'vue'
import { armarEscena, buscar } from '@/deposito/escena'
import { cambiaBloqueado, copias, magnetismo, ordenar, unidades, type Eje, type Orden } from '@/deposito/edicion'
import Menu from 'primevue/menu'
import Message from 'primevue/message'
import { useToast } from 'primevue/usetoast'
import { http, mensajeError } from '@/shared/api/httpClient'
import { sesion } from '@/sesion'
import { escalar, type Figura } from '@/deposito/escalaPdf'
import { girarContorno, girarDocumento, type Giro } from '@/deposito/giro'
import { capacidad, medidaPositiva } from '@/deposito/capacidad'
import { conAjuste, tramosDe, avisosDe, type Tramo, type Ajuste } from '@/deposito/modulosRack'
import SelectorMueble from '@/deposito/SelectorMueble.vue'
import { instanciar, type Plantilla } from '@/deposito/plantillas'
import AccesoMueble from '@/deposito/AccesoMueble.vue'
import { accesoDe } from '@/deposito/acceso'
import OpcionesMueble from '@/deposito/OpcionesMueble.vue'
import { claveNicho, desdeUniforme, errorNichos, type Nicho } from '@/deposito/nichos'
import TramosRack from '@/deposito/TramosRack.vue'
import Contenedores from '@/deposito/Contenedores.vue'
import { errorContenedores, huecos } from '@/deposito/contenedores'
import { incidencias, type Objetivo } from '@/deposito/incidencias'
import MedidasIndividuales from '@/deposito/MedidasIndividuales.vue'
import { centro as anclaCentral, prepararTamano, MAXIMO, type Ancla, type PreviaTamano } from '@/deposito/redimension'
import DimensionesFisicas from '@/deposito/DimensionesFisicas.vue'
import { tipoDe, almacena, copiarMueble, crearMueble, ficha, type Configuracion, type TipoMueble } from '@/deposito/mobiliario'
import PlanoSvg from '@/deposito/PlanoSvg.vue'
// Three.js pesa: se carga recién al abrir la vista 3D.
const Vista3D = defineAsyncComponent(() => import('@/deposito/Vista3D.vue'))
import { Historial } from '@/deposito/historial'
import { planoEjemplo } from '@/deposito/ejemplo'
import { enderezar, MAXIMO_BYTES, MAXIMO_ORIGINAL } from '@/deposito/imagen'
import { area, errorContorno, escribirPuntos, formaDelPlano, largosDeParedes, leerPuntos, limites, MINIMO_PUNTOS, partirLado, redondear } from '@/deposito/contorno'
import {
  ajustar, avisos as calcularAvisos, calibrar, codigoEstanteria, codigoUbicacion, copia, fila, normalizarGiro, nuevoId, numeroLibre,
  CAMBIOS_SIN_GUARDAR, SECTORES_SUGERIDOS, ubicacionesDe, ZONAS, type Croquis, type Documento, type Estanteria, type Punto, type Sector, type TipoZona, type Zona,
} from '@/deposito/modelo'

const toast = useToast()
const enDesarrollo = import.meta.env.DEV

const plantaLista=ref(false)
const nombrePlanta=ref('')
function listarPlanta(lista:boolean,nombre:string){plantaLista.value=lista;nombrePlanta.value=nombre}
const cargando = ref(true)
const errorCarga = ref('')
const version = ref(0)
const croquis = ref<Croquis | null>(null)
const doc = ref<Documento | null>(null)
/** Cómo quedó en la base: para saber si hay cambios sin guardar. */
const guardado = ref('')
const historial = reactive(new Historial<Documento>())
const seleccion = ref<string | null>(null)
const plano = ref<InstanceType<typeof PlanoSvg> | null>(null)
/** 2D o 3D sobre el mismo documento: cambiar no pierde cambios, historial ni selección. */
const vista = ref<'2d' | '3d'>('2d')
const camaraMovil = shallowRef<import('@/deposito/Vista3D.vue').CamaraMovil>()
const claveMedidas = 'mororack.deposito.mostrarMedidas'
const mostrarMedidas = ref(false)
onMounted(() => {
  try { mostrarMedidas.value = localStorage.getItem(claveMedidas) === '1' }
  catch { /* El navegador puede bloquear el almacenamiento local. */ }
})
function alternarMedidas() {
  mostrarMedidas.value = !mostrarMedidas.value
  try { localStorage.setItem(claveMedidas, mostrarMedidas.value ? '1' : '0') }
  catch { /* La preferencia sigue activa en esta vista. */ }
}
function verEn(v: '2d' | '3d') {
  if (v === '3d' && modo.value === 'escala') cancelarEscala()
  if (v === '3d' && modo.value === 'contorno') terminarContorno()
  vista.value = v
}

// En el celular sólo se mira: editar con el dedo en una pantalla chica lleva a errores.
const anchoPantalla = ref(window.innerWidth)
const altoPantalla=ref(window.innerHeight)
const ventana = window.visualViewport
const ajusteBusqueda = shallowRef<{ top: string; height: string }>()
let campoActivo: HTMLElement | null = null
let alturaInicial = 0
let desplazamiento: { antes: number; despues: number } | undefined
let cuadro = 0

function enfocarCampo(evento: FocusEvent) {
  const campo = evento.target
  if (!(campo instanceof HTMLElement) || !campo.matches('input:not([type=checkbox],[type=radio],[type=range]),textarea')) return
  if (!campoActivo) alturaInicial = ventana?.height ?? window.innerHeight
  campoActivo = campo
  programarAjuste()
}

function programarAjuste() {
  if (campoActivo && !cuadro) cuadro = requestAnimationFrame(ajustarCampo)
}

function ajustarCampo() {
  cuadro = 0
  const alto = ventana?.height ?? window.innerHeight
  const borde = ventana?.offsetTop ?? 0
  const campo = campoActivo === document.activeElement ? campoActivo : null
  if (!campo || alto >= alturaInicial || (ventana && ventana.scale !== 1)) {
    ajusteBusqueda.value = undefined
    if (desplazamiento && window.scrollY === desplazamiento.despues)
      window.scrollTo({ top: desplazamiento.antes, behavior: 'instant' })
    desplazamiento = undefined
    if (!campo) campoActivo = null
    return
  }
  if (campo.closest('.barra-movil')) {
    ajusteBusqueda.value = { top: borde + 'px', height: alto + 'px' }
    return
  }
  ajusteBusqueda.value = undefined
  const panel = campo.closest('.panel')
  if (panel) {
    const limites = panel.getBoundingClientRect()
    const r = campo.getBoundingClientRect()
    if (r.top < limites.top || r.bottom > limites.bottom)
      panel.scrollTop += Math.floor(r.top - limites.top)
  }
  const rect = campo.getBoundingClientRect()
  const delta = rect.top < borde ? Math.floor(rect.top - borde) : Math.max(0, Math.ceil(rect.bottom - borde - alto))
  if (delta) {
    const antes = desplazamiento?.antes ?? window.scrollY
    window.scrollBy({ top: delta, behavior: 'instant' })
    desplazamiento = { antes, despues: window.scrollY }
  }
}

const alCambiarTamano = () => {
  const gira = anchoPantalla.value !== window.innerWidth
  if (gira) alturaInicial = window.innerHeight
  anchoPantalla.value = window.innerWidth
  // El teclado puede reducir el alto sin que la tablet haya cambiado de orientación.
  if (gira || !campoActivo || window.innerHeight >= alturaInicial) altoPantalla.value = window.innerHeight
  programarAjuste()
}
const esCelular = computed(() => anchoPantalla.value < 768 ||
  (anchoPantalla.value<=1024 && altoPantalla.value<=520 && window.matchMedia('(pointer: coarse)').matches))
const puedeEditar = computed(() => sesion.puede('deposito.editar'))
const edicion=ref(true)
const editable = computed(() => edicion.value && puedeEditar.value && !esCelular.value)

const sinGuardar = computed(() => doc.value !== null && (JSON.stringify(doc.value) !== guardado.value ||
  doc.value.estanterias.some(e => utiles.some(u => claveUtil(e, u.clave) in borradores))))
// Que la pantalla de etiquetas (en esta u otra pestaña) sepa que hay cambios sin guardar.
const marcarSinGuardar = (si: boolean) => (si ? localStorage.setItem(CAMBIOS_SIN_GUARDAR, String(Date.now())) : localStorage.removeItem(CAMBIOS_SIN_GUARDAR))
watch(sinGuardar, marcarSinGuardar, { immediate: true })
const alOcultarPagina = () => marcarSinGuardar(false)

const router = useRouter()
const puedeEtiquetas = computed(() => sesion.puede('deposito.etiquetas'))
function irAEtiquetas() {
  if (sinGuardar.value) { toast.add({ severity: 'warn', summary: 'Guardá el plano antes de imprimir', detail: 'Las etiquetas salen de lo guardado.', life: 5000 }); return }
  void router.push({path:'/deposito/etiquetas',query:{plantaId}})
}
const listaAvisos = computed(() => (doc.value ? calcularAvisos(doc.value) : []))
const conflictoFisico = computed(() => {
  if (!doc.value || !guardado.value || !listaAvisos.value.some(a=>a.tipo==='superpuestas')) return null
  return errorCambio(JSON.parse(guardado.value) as Documento, doc.value)
})
const bloqueos = computed(() => {
  const muebles = new Set(doc.value?.estanterias.map(e => e.id))
  return listaAvisos.value.filter(a => a.tipo === 'repetido' || a.tipo === 'contorno' ||
    (a.tipo === 'superpuestas' && !!conflictoFisico.value) ||
    (a.tipo === 'fuera' && a.ids.some(id => muebles.has(id))))
})
const marcados = computed(() => listaAvisos.value.flatMap((a) => a.ids))
const totalUbicaciones = computed(() => (doc.value?.estanterias ?? []).reduce((n, e) => n + ubicacionesDe(e), 0) + (doc.value?.zonas.length ?? 0))

const completa=ref(false)
const opcionesMoviles=ref(false)
const inferiorAbierto=ref(false)
const destinoBuscador=ref<HTMLElement|null>(null)
const destinoCamaras=ref<HTMLElement|null>(null)
watch([vista,seleccion,esCelular],()=>{opcionesMoviles.value=false})
watch([seleccion,esCelular],()=>{inferiorAbierto.value=false})
function cambiarPantalla() {
  opcionesMoviles.value=false
  completa.value=!completa.value
}

const tamano = shallowRef<PreviaTamano | null>(null)
const ancla = ref<Ancla>(anclaCentral)
watch(seleccion, () => { ancla.value = anclaCentral })
const elegido = computed(() => {
  const d = doc.value
  const id = seleccion.value
  if (!d || !id) return null
  const estanteria = tamano.value?.pieza.id === id ? tamano.value.pieza : d.estanterias.find((e) => e.id === id)
  if (estanteria) return { tipo: 'estanteria' as const, pieza: estanteria }
  const sector = d.sectores.find((s) => s.id === id)
  if (sector) return { tipo: 'sector' as const, pieza: sector }
  const zona = d.zonas.find((z) => z.id === id)
  if (zona) return { tipo: 'zona' as const, pieza: zona }
  return null
})

const verOcupacion=ref(false)
const coloresOcupacion=shallowRef<Map<string,string>>()
const producto = reactive({ ancho: '', fondo: '', altura: '', giro:false, capas:'1' })
function usarMedidas(m:Medidas) {
  Object.assign(producto,{ancho:String(m.ancho??''),fondo:String(m.fondo??''),altura:String(m.alto??''),giro:m.giro,capas:String(m.capas??1)})
  toast.add({severity:'info',summary:'Medidas cargadas en el calculador',detail:'Seleccioná un mueble de almacenamiento para ver la estimación.',life:3500})
}
const utiles = [
  { clave: 'anchoUtilCm', etiqueta: 'Ancho útil (cm)', id: 'util' },
  { clave: 'alturaUtilCm', etiqueta: 'Altura útil (cm)', id: 'altura-util' },
] as const
type CampoUtil = typeof utiles[number]['clave']
const borradores = reactive<Record<string, string>>({})
const claveUtil = (e: Estanteria, campo: CampoUtil) => e.id + campo
const textoCm = (n: number) => String(n).replace('.', ',')
function valorUtil(e: Estanteria, campo: CampoUtil) {
  return borradores[claveUtil(e, campo)] ?? (e[campo] == null ? '' : textoCm(e[campo]))
}
function invalida(e: Estanteria, campo: CampoUtil) {
  const texto = borradores[claveUtil(e, campo)]
  return texto !== undefined && medidaPositiva(texto) === null
}
const pendienteUtil = computed(() => doc.value?.estanterias.find(e => utiles.some(u => invalida(e, u.clave))))
function editarUtil(e: Estanteria, campo: CampoUtil, texto: string) {
  const clave = claveUtil(e, campo)
  borradores[clave] = texto
}
function confirmarUtil(e: Estanteria, campo: CampoUtil) {
  const clave = claveUtil(e, campo)
  if (borradores[clave] === undefined) return
  const valor = medidaPositiva(borradores[clave])
  if (valor == null) return
  if (valor !== e[campo]) cambiar(() => { e[campo] = valor })
  delete borradores[clave]
}
const calculo = computed(() => {
  const pieza = elegido.value
  if (pieza?.tipo !== 'estanteria') return null
  const e = pieza.pieza
  if (!almacena(e) || utiles.some(u => invalida(e, u.clave))) return null
  const indice = e.distribucion?.nichos ? Math.max(0,e.distribucion.nichos.findIndex(n=>claveNicho(n)===nichoActivo.value)) : indiceActivo.value
  return capacidad(e, producto.ancho, producto.fondo, producto.altura, nivelActivo.value, posicionActiva.value || 1, indice, doc.value?.contenedores, producto.giro, Number(producto.capas === '' ? 1 : producto.capas))
})

async function cargar() {
  cargando.value = true
  try {
    const { data } = await http.get('/deposito',{params:{plantaId}})
    pasilloLibre=data.pasilloLibre??1
    version.value = data.version
    croquis.value = data.croquis
    doc.value = data.plano ? { plano: data.plano, sectores: data.sectores, estanterias: data.estanterias, zonas: data.zonas, contenedores: data.contenedores ?? [] } : null
    guardado.value = doc.value ? JSON.stringify(doc.value) : ''
    for (const clave of Object.keys(borradores)) delete borradores[clave]
    historial.limpiar()
    seleccion.value = null
    errorCarga.value = ''
  } catch (e) {
    errorCarga.value = mensajeError(e)
  } finally {
    cargando.value = false
  }
}

/** Todo cambio pasa por acá: así se puede deshacer. */
const revision = ref(0)
function advertir(summary: string) {
  toast.add({ severity: 'warn', summary, life: 5000 })
  return false
}
function aceptar(antes: Documento, despues: Documento, maniobra = false) {
  if(cambiaBloqueado(antes.estanterias,despues.estanterias,fijos.value)) return advertir('Desbloqueá el mueble antes de modificarlo.')
  const lista = despues.contenedores ?? []
  const error = errorCambio(antes, despues, maniobra) ||
    (lista.length && errorContenedores(lista, despues.estanterias.flatMap(huecos)))
  return !error || advertir(error)
}
function cambiar(accion: (d: Documento) => void, maniobra = false, imagen = false) {
  if (!(imagen ? permiteImagen.value : editable.value) || !doc.value) return
  const antes = copia(doc.value)
  accion(doc.value)
  if (!aceptar(antes, doc.value, maniobra)) {
    doc.value = antes
    revision.value++
    return false
  }
  historial.registrar(antes)
  return true
}

function deshacer() {
  const anterior = doc.value && historial.deshacer(doc.value)
  if (anterior && doc.value) {
    if (aceptar(doc.value, anterior, true)) doc.value = anterior
    else historial.rehacer(doc.value)
  }
}
function rehacer() {
  const siguiente = doc.value && historial.rehacer(doc.value)
  if (siguiente && doc.value) {
    if (aceptar(doc.value, siguiente, true)) doc.value = siguiente
    else historial.deshacer(doc.value)
  }
}

// ——— Plano nuevo ———
const nuevo = reactive({ nombre: 'Depósito Empire', ancho: '20', largo: '12', alto: '4' })
const numero = (texto: string | number) => Number(String(texto).replace(',', '.'))

function crearPlano() {
  const [ancho, largo, alto] = [numero(nuevo.ancho), numero(nuevo.largo), numero(nuevo.alto)]
  if (!(ancho > 0 && largo > 0 && alto > 0)) { toast.add({ severity: 'warn', summary: 'Escribí el ancho, el largo y el alto en metros.', life: 4000 }); return }
  doc.value = {
    plano: { nombre: nuevo.nombre.trim() || 'Depósito', ancho, largo, alto, croquisEscala: 0.02, croquisX: 0, croquisY: 0, croquisOpacidad: 0.5, contorno: null },
    sectores: [], estanterias: [], zonas: [],
  }
}

function cargarEjemplo() {
  if(doc.value?.estanterias.some(e=>fijos.value.has(e.id))) return advertir('Desbloqueá los muebles antes de sustituir el plano.')
  if (doc.value && (doc.value.estanterias.length || doc.value.sectores.length) && !window.confirm('El plano de ejemplo reemplaza lo dibujado (se puede deshacer). ¿Seguir?')) return
  if(doc.value?.contenedores?.some(c=>c.destino)) return advertir('Retirá primero los contenedores antes de reemplazar el plano.')
  const ejemplo = planoEjemplo(nuevoId)
  ejemplo.contenedores = doc.value?.contenedores?.map(c=>({...c,destino:null,x:0,z:0}))
  if (!aceptar({ ...ejemplo, estanterias: [] }, ejemplo)) return
  if (doc.value) historial.registrar(doc.value)
  doc.value = ejemplo
  seleccion.value = null
  window.setTimeout(() => plano.value?.encuadrar())
}

// ——— Agregar piezas ———
function lugarLibre(): Punto {
  const c = plano.value?.centro() ?? { x: 1, y: 1 }
  return { x: ajustar(c.x), y: ajustar(c.y) }
}

const nivelRack = ref(1)
const espacioRack = ref(0)

const rackActual = computed(() => elegido.value?.tipo === 'estanteria' ? elegido.value.pieza : null)
const individual = ref(false)
const socio = ref('')
watch(seleccion,()=>{socio.value=''; individual.value=false})
const estacion = computed(()=>rackActual.value && doc.value ? integrantes(doc.value.estanterias,rackActual.value) : [])
const adicionales=ref<string[]>([])
const panelVisible=ref(true)
const herramientasVisibles=ref(true)
const opcionesPlano = ref(false)
function cerrarOpcionesPlano() {
  if (modo.value !== 'normal') return
  opcionesPlano.value = false
  document.getElementById('mas-plano')?.focus()
}
const herramienta=ref<'rectangulo'|'medir'|null>(null)
const regla=ref<Punto[]>([])
const magnetico=ref(false)
const acciones=ref(false)
const eje=ref<Eje>('x')
const etiquetasOrden=computed(()=>({inicio:eje.value==='x'?'Izquierda':'Arriba',centro:'Centros',fin:eje.value==='x'?'Derecha':'Abajo',distribuir:'Distribuir'}))
const hueco=ref('0,10')
const repeticiones=ref(1)
const consultaRapida=ref('')
const entradaRapida=ref<HTMLInputElement>()
const claveFijos='mororack.deposito.bloqueados'
const fijos=ref(new Set<string>())
try { fijos.value=new Set<string>(JSON.parse(localStorage.getItem(claveFijos)??'[]')) } catch { /* Preferencia local opcional. */ }
const fijo=computed(()=>!!seleccion.value && fijos.value.has(seleccion.value))
const seleccionados=computed(()=>{
  const e=rackActual.value
  if(!doc.value || !e) return []
  if(!adicionales.value.length) return individual.value?[e]:estacion.value
  const ids=new Set([e.id,...adicionales.value])
  const estaciones=new Set(doc.value.estanterias.filter(p=>ids.has(p.id)).map(p=>p.mueble?.estacion).filter(Boolean))
  return doc.value.estanterias.filter(p=>ids.has(p.id)||(p.mueble?.estacion && estaciones.has(p.mueble.estacion)))
})
const conjunto=computed(()=>seleccionados.value.map(p=>p.id))
const multiple=computed(()=>adicionales.value.length>0 && conjunto.value.length>1)
const hayBloqueo=computed(()=>conjunto.value.some(id=>fijos.value.has(id)))
watch(seleccion,id=>{ if(!id||!adicionales.value.includes(id)) adicionales.value=[] },{flush:'sync'})
watch(vista,()=>{herramienta.value=null;regla.value=[]})
watch(individual,v=>{if(v) adicionales.value=[]})
function seleccionarVarios(ids:string[]) {
  herramienta.value=null
  const unicos=[...new Set(ids)]
  adicionales.value=unicos.length>1?unicos:[]
  seleccion.value=unicos[0]??null
  individual.value=false
}
function elegirPieza(id:string|null,sumar=false) {
  if(!id) { seleccionarVarios([]); return }
  const e=doc.value?.estanterias.find(p=>p.id===id)
  if(sumar && e && doc.value) {
    const grupo=integrantes(doc.value.estanterias,e).map(p=>p.id)
    seleccionarVarios(conjunto.value.includes(id)?conjunto.value.filter(i=>!grupo.includes(i)):[...conjunto.value,...grupo])
  } else {
    if(!conjunto.value.includes(id)) adicionales.value=[]
    seleccion.value=id
  }
}
function alternarBloqueo() {
  if(!editable.value||!rackActual.value) return
  const id=rackActual.value.id
  if(fijos.value.has(id)) fijos.value.delete(id)
  else fijos.value.add(id)
  try {localStorage.setItem(claveFijos,JSON.stringify([...fijos.value]))}
  catch {advertir('El bloqueo solo durará esta sesión.')}
}
function alternarHerramienta(tipo:'medir'|'rectangulo') {
  regla.value=[]
  herramienta.value=herramienta.value===tipo?null:tipo
}
function medir(a:Punto,b:Punto) {
  regla.value=[a,b]
  herramienta.value=null
}
function organizar(orden:Orden) {
  if(!editable.value || hayBloqueo.value) return
  const distancia=numero(hueco.value)
  if(orden==='separar' && (!hueco.value.trim()||!Number.isFinite(distancia)||distancia<0)) return advertir('Ingresá una separación de cero o más metros.')
  const grupo=seleccionados.value
  if(unidades(grupo).length<2) return advertir('Seleccioná al menos dos muebles o estaciones.')
  const propuesta=copia(grupo)
  const error=ordenar(propuesta,eje.value,orden,distancia)
  if(error) return advertir(error)
  cambiar(()=>grupo.forEach((p,i)=>{p.x=propuesta[i]!.x;p.y=propuesta[i]!.y}))
}
function duplicarVarios() {
  if(!editable.value || !doc.value || !rackActual.value) return
  const cantidad=Number(repeticiones.value), espacio=numero(hueco.value)
  if(!Number.isInteger(cantidad)||cantidad<1||cantidad>50||!hueco.value.trim()||!Number.isFinite(espacio)||espacio<0)
    return advertir('Indicá de 1 a 50 copias y una separación de cero o más metros.')
  const nuevas=copias(doc.value.estanterias,seleccionados.value,cantidad,eje.value,espacio,nuevoId)
  if(individual.value) for(const p of nuevas) if(p.mueble) p.mueble.estacion=null
  if(cambiar(d=>d.estanterias.push(...nuevas))) seleccionarVarios(nuevas.map(p=>p.id))
}
const escenaBusqueda=computed(()=>doc.value?armarEscena(doc.value):null)
async function buscarRapido(){
  if(!doc.value||!escenaBusqueda.value) return
  regla.value=[]
  if(esCelular.value) entradaRapida.value?.blur()
  const r=buscar(doc.value,escenaBusqueda.value,consultaRapida.value)
  if(!r) return advertir('No se encontró el código en el plano.')
  const u=r.tipo==='ubicacion'?r.ubicacion:null
  const p=r.tipo==='estanteria'?r.estanteria:r.tipo==='zona'?r.zona:r.ubicacion
  seleccionarVarios([r.tipo==='ubicacion'?r.ubicacion.estanteriaId:r.tipo==='zona'?r.zona.id:r.estanteria.id])
  panelVisible.value=true
  await nextTick()
  plano.value?.mostrar(p)
  if(u) {
    const destino=u.contenedor?.destino
    enfocarEspacio(destino?.nivel??u.nivel,destino?destino.posicion%100:u.posicion,destino?Math.floor(destino.posicion/100):(u.tramo??1)-1)
    toast.add({severity:'info',summary:u.codigo,detail:u.padre??('Nivel '+nivelRack.value+' · Posición '+espacioRack.value),life:3500})
  }
}
function enfocarEspacio(nivel:number,posicion:number,tramo:number) {
  indiceRack.value=tramo
  nivelRack.value=nivel
  espacioRack.value=posicion
  const n=rackActual.value?.distribucion?.nichos?.find(n=>n.nivel===nivel&&n.posicion===posicion)
  if(n) nichoActivo.value=claveNicho(n)
}
const menuPieza=ref<InstanceType<typeof ContextMenu>>()
function contextual(id:string,e:MouseEvent) {
  elegirPieza(id)
  menuPieza.value?.show(e)
}
const opcionesPieza=computed(()=>[
  {label:'Propiedades',icon:'pi pi-list',command:()=>{panelVisible.value=true;seleccionarVarios(seleccion.value?[seleccion.value]:[])}},
  ...(editable.value?[
    {label:fijo.value?'Desbloquear':'Bloquear',icon:fijo.value?'pi pi-lock-open':'pi pi-lock',command:alternarBloqueo},
    {label:'Duplicar',icon:'pi pi-copy',command:duplicar},
    {label:'Alinear y distribuir',icon:'pi pi-align-left',command:()=>{acciones.value=true}},
    {label:'Girar 90°',icon:'pi pi-refresh',disabled:fijo.value||multiple.value,command:()=>girar(90)},
    {label:'Quitar',icon:'pi pi-trash',disabled:fijo.value||multiple.value,command:quitar}
  ]:[])
])
function unir() {
  const otro=doc.value?.estanterias.find(p=>p.id===socio.value)
  if(!otro || !doc.value || !rackActual.value) return
  const miembros=[...estacion.value,...integrantes(doc.value.estanterias,otro)]
  const id=rackActual.value.mueble?.estacion || otro.mueble?.estacion || nuevoId()
  cambiar(()=>agrupar(miembros,id))
  socio.value=''
  individual.value=false
}
function grupoActivo(e:Estanteria) {
  if(multiple.value && conjunto.value.includes(e.id)) return seleccionados.value
  return individual.value && seleccion.value===e.id ? [e] : integrantes(doc.value!.estanterias,e)
}
function desplazar(e:Estanteria,p:Punto) {
  const grupo=grupoActivo(e)
  return cambiar(()=>trasladar(grupo,p.x-e.x,p.y-e.y),grupo.length===1 && libre.value)
}
const indiceRack = ref(0)
const tramos = computed(()=>rackActual.value && almacena(rackActual.value) ? tramosDe(rackActual.value) : [])
const indiceActivo = computed(()=>Math.max(0,Math.min(indiceRack.value,tramos.value.length-1)))
const tramoActual = computed(()=>tramos.value[indiceActivo.value])
const nivelActivo = computed(()=>Math.min(nivelRack.value,tramoActual.value?.niveles.length ?? 1))
const nivelActual = computed(()=>tramoActual.value?.niveles[nivelActivo.value-1])
const posicionActiva = computed(()=>Math.min(espacioRack.value,nivelActual.value?.espacios.length ?? 1))
const ajusteActual = computed(()=>tramoActual.value?.ajustes.find(a=>a.nivel===nivelActivo.value && a.posicion===posicionActiva.value))
function elegirTramo(i:number) {
  indiceRack.value=i
  nivelRack.value=1
  espacioRack.value=0
}
function cambiarTramos(lista:Tramo[]|null) {
  const e = rackActual.value
  if (e) cambiar(()=>{ e.distribucion={ ajustes:[], ...e.distribucion, tramos:lista } })
}
const nichoActivo = ref(0)
const nichoSeleccionado = computed(()=>rackActual.value?.distribucion?.nichos?.find(n=>claveNicho(n)===nichoActivo.value))
function cambiarNichos(lista:Nicho[]|null,ultimo?:number) {
  const e=rackActual.value
  if(!e || tipoDe(e)!=='Modular') return
  const error=lista && errorNichos(e,lista)
  if(error) return advertir(error)
  cambiar(()=>{e.distribucion={ajustes:[],...e.distribucion,nichos:lista,ultimoNicho:ultimo ?? e.distribucion?.ultimoNicho ?? 0}})
}
const tramosInvalidos = computed(()=>doc.value?.estanterias.some(e=>e.distribucion?.nichos ? !!errorNichos(e,e.distribucion.nichos) : e.distribucion?.tramos && avisosDe(e).length))
const avisosRack = computed(() => doc.value?.estanterias.flatMap(e => {
  if (!almacena(e)) return []
  const nichos=e.distribucion?.nichos
  const error=nichos?errorNichos(e,nichos):avisosDe(e).join(' ')
  return error?[{texto:codigoEstanteria(e)+' · '+error,objetivos:[{id:e.id}]}]:[]
}) ?? [])
const revisando=ref(false)
const informe=computed(()=>doc.value && revisando.value ? incidencias(doc.value,listaAvisos.value,avisosRack.value) : [])
const criticos=computed(()=>informe.value.filter(i=>!i.aviso).length)
const elementos=computed(()=>new Map<string,{p:Punto;nombre:string}>([
  ...(doc.value?.estanterias??[]).map(e=>[e.id,{p:e,nombre:codigoEstanteria(e)}] as const),
  ...(doc.value?.zonas??[]).map(z=>[z.id,{p:z,nombre:z.nombre}] as const),
]))
async function verIncidencia({id,destino}:Objetivo) {
  revisando.value=false
  verEn('2d')
  seleccionarVarios(id?[id]:[])
  panelVisible.value=true
  await nextTick()
  const elemento=elementos.value.get(id)
  if(elemento) plano.value?.mostrar(elemento.p)
  else plano.value?.encuadrar()
  if(destino) enfocarEspacio(destino.nivel,destino.posicion%100,Math.floor(destino.posicion/100))
}

let sesionTamano: ReturnType<typeof prepararTamano> | null = null
function iniciarTamano(fija: Ancla) {
  const e = rackActual.value
  if (!doc.value || !e || !editable.value) return
  sesionTamano = prepararTamano(doc.value, e, fija)
  tamano.value = { pieza: e, fija, limite: null }
}
function cambiarTamano(delta: Punto) {
  if (sesionTamano) tamano.value = sesionTamano.arrastrar(delta, iman.value)
}
function aplicarTamano(e: Estanteria, nueva: Estanteria) {
  const { x, y, ancho, profundidad } = nueva
  if (e.ancho !== ancho || e.profundidad !== profundidad)
    cambiar(() => Object.assign(e, { x, y, ancho, profundidad }))
}
function terminarTamano(confirmar: boolean) {
  const fin = tamano.value
  sesionTamano = null
  tamano.value = null
  const e = rackActual.value
  if (confirmar && fin && e?.id === fin.pieza.id) aplicarTamano(e, fin.pieza)
}

function cambiarMedida(e: Estanteria, clave: 'ancho' | 'alto' | 'profundidad' | 'niveles' | 'posicionesPorNivel', input: HTMLInputElement) {
  const v = medidaPositiva(input.value)
  const maximo = { ancho: MAXIMO, alto: 30, profundidad: MAXIMO, niveles: 20, posicionesPorNivel: 99 }[clave]
  const entero = clave === 'niveles' || clave === 'posicionesPorNivel'
  if (v == null || v > maximo || (entero && !Number.isInteger(v))) {
    toast.add({ severity: 'warn', summary: 'Ingresá un valor ' + (entero ? 'entero ' : '') + 'mayor que cero y hasta ' + maximo + '.', life: 4500 })
  } else if (clave === 'ancho' || clave === 'profundidad') {
    const resultado = prepararTamano(doc.value!, e, ancla.value).numerica(clave, v)
    if (resultado.error) { revision.value++; advertir(resultado.error) }
    else aplicarTamano(e, resultado.pieza)
  } else if (e[clave] !== v) cambiar(() => { e[clave] = v })
  input.value = textoCm(doc.value!.estanterias.find(p => p.id === e.id)![clave])
}

function ajustarInterior(e: Estanteria, clave: CampoUtil | 'largoEspacioM', input: HTMLInputElement) {
  const valor = medidaPositiva(input.value)
  const actual = ajusteActual.value
  const anterior = clave === 'largoEspacioM' ? e.distribucion?.largoEspacioM : actual?.[clave]
  if (input.value.trim() && valor == null) {
    toast.add({ severity: 'warn', summary: 'La medida debe ser mayor que cero.', life: 4000 })
    input.value = anterior == null ? '' : textoCm(anterior)
    return
  }
  if (valor === (anterior ?? null)) return
  if (clave === 'largoEspacioM') {
    cambiar(() => { e.distribucion = { ajustes: [], ...e.distribucion, largoEspacioM: valor } })
  } else {
    const ajuste: Ajuste = { nivel: nivelActivo.value, posicion: posicionActiva.value, ...actual, [clave]: valor }
    if (e.distribucion?.tramos) {
      const { ajustes } = conAjuste({ ajustes:tramoActual.value!.ajustes },ajuste)
      cambiarTramos(e.distribucion.tramos.map((t,i)=>i===indiceActivo.value ? {...t,ajustes} : t))
    } else cambiar(() => { e.distribucion = conAjuste(e.distribucion, ajuste) })
  }
}

function insertarPlantilla(t:Plantilla) {
  if(!editable.value || !doc.value) return false
  const {pieza,contenedores}=instanciar(t,doc.value,rackActual.value?.pasillo??pasilloLibre,lugarLibre())
  if(pieza.numero>99) return advertir('No quedan números libres en este pasillo.')
  return colocarMueble(pieza,contenedores)
}

function agregarEstanteria(tipo: TipoMueble = 'Rack') {
  const base = rackActual.value
  const pasillo = base?.pasillo ?? pasilloLibre
  const e = crearMueble(tipo, {
    id: nuevoId(), pasillo, numero: numeroLibre(doc.value!.estanterias, pasillo),
    ...lugarLibre(), sectorId: base?.sectorId ?? null,
  })
  return colocarMueble(e,[])
}
function colocarMueble(e:Estanteria,contenedores:NonNullable<Documento['contenedores']>) {
  const lugar = ubicar(espacioMueble(doc.value!, e), e)
  if (!lugar) return advertir('El mueble no entra en la superficie disponible con sus medidas y giro actuales.')
  e.x = lugar.x
  e.y = lugar.y
  if (!cambiar(d => {
    d.estanterias.push(e)
    if(contenedores.length) (d.contenedores??=[]).push(...contenedores)
  })) return false
  seleccion.value = e.id
  nivelRack.value = 1
  espacioRack.value = 0
  return true
}

function configurarMueble(opciones: Configuracion) {
  const e = rackActual.value
  if (e && tipoDe(e) === opciones.tipo) cambiar(() => { e.mueble = {...opciones,estacion:e.mueble?.estacion} })
}

const menuSector = ref<InstanceType<typeof Menu> | null>(null)
const opcionesSector = computed(() => [
  ...SECTORES_SUGERIDOS.filter((s) => !doc.value?.sectores.some((x) => x.nombre === s.nombre)).map((s) => ({ label: s.nombre, command: () => agregarSector(s.nombre, s.color) })),
  { label: 'Otro sector', command: () => agregarSector('Sector nuevo', '#455a64') },
])
function agregarSector(nombre: string, color: string) {
  const s: Sector = { id: nuevoId(), nombre, color, ...lugarLibre(), ancho: 4, largo: 3, rotacion: 0 }
  cambiar((d) => d.sectores.push(s))
  seleccion.value = s.id
}

const menuZona = ref<InstanceType<typeof Menu> | null>(null)
const opcionesZona = computed(() => (Object.keys(ZONAS) as TipoZona[]).map((tipo) => ({ label: ZONAS[tipo].nombre, command: () => agregarZona(tipo) })))
function agregarZona(tipo: TipoZona) {
  const usados = new Set(doc.value!.zonas.map((z) => z.codigo))
  let codigo = ZONAS[tipo].codigo
  for (let n = 2; usados.has(codigo); n++) codigo = `${ZONAS[tipo].codigo}-${n}`
  const z: Zona = { id: nuevoId(), tipo, nombre: ZONAS[tipo].nombre, codigo, ...lugarLibre(), ancho: 2, largo: 2, rotacion: 0 }
  cambiar((d) => d.zonas.push(z))
  seleccion.value = z.id
}

// ——— Fila de estanterías ———
const filaAbierta = ref(false)
const datosFila = reactive({ cantidad: '5', separacion: '0' })
function abrirFila() {
  if (elegido.value?.tipo !== 'estanteria') agregarEstanteria()
  filaAbierta.value = true
}
function crearFila() {
  const base = elegido.value?.tipo === 'estanteria' ? elegido.value.pieza : null
  const cantidad = Math.round(numero(datosFila.cantidad))
  const separacion = numero(datosFila.separacion)
  if (!base || !(cantidad >= 2 && cantidad <= 50) || !(separacion >= 0)) {
    toast.add({ severity: 'warn', summary: 'La fila va de 2 a 50 muebles, con una separación de 0 o más metros.', life: 4000 })
    return
  }
  const nuevas = fila(base, cantidad, separacion, nuevoId)
  for (const nueva of nuevas) if (nueva.mueble?.estacion) nueva.mueble.estacion=null
  if (!cambiar(d => d.estanterias.push(...nuevas))) return
  filaAbierta.value = false
  toast.add({ severity: 'success', summary: `Fila de ${cantidad}: ${codigoEstanteria(base)} a ${codigoEstanteria(nuevas.at(-1)!)}`, life: 3000 })
}

// ——— Pieza elegida ———
function duplicar() {
  if(!editable.value) return
  if(multiple.value) return duplicarVarios()
  const actual = elegido.value
  if (!actual) return
  const id = nuevoId()
  if (actual.tipo === 'estanteria') {
    const e = actual.pieza
    const copiaE: Estanteria = { ...copiarMueble(e), id, numero: numeroLibre(doc.value!.estanterias, e.pasillo, e.numero + 1), x: ajustar(e.x + 0.5), y: ajustar(e.y + 0.5) }
    if (copiaE.mueble) copiaE.mueble.estacion=null
    const libre = ubicar(espacioMueble(doc.value!, copiaE), copiaE)
    if (!libre) return advertir('No hay lugar libre para la copia.')
    copiaE.x = libre.x
    copiaE.y = libre.y
    if (!cambiar(d => d.estanterias.push(copiaE))) return
  } else if (actual.tipo === 'sector') {
    cambiar((d) => d.sectores.push({ ...actual.pieza, id, codigo: null, nombre: `${actual.pieza.nombre} (copia)`, x: ajustar(actual.pieza.x + 0.5), y: ajustar(actual.pieza.y + 0.5) }))
  } else {
    const usados = new Set(doc.value!.zonas.map((z) => z.codigo))
    let codigo = `${actual.pieza.codigo}-2`
    for (let n = 3; usados.has(codigo); n++) codigo = `${actual.pieza.codigo}-${n}`
    cambiar((d) => d.zonas.push({ ...actual.pieza, id, codigo, x: ajustar(actual.pieza.x + 0.5), y: ajustar(actual.pieza.y + 0.5) }))
  }
  seleccion.value = id
}

function girar(grados: number) {
  if(multiple.value || fijo.value) return
  const actual = elegido.value
  if (actual) cambiar(() => { actual.pieza.rotacion = normalizarGiro(actual.pieza.rotacion + grados) }, libre.value)
}

function quitar() {
  if(multiple.value || fijo.value) return
  const actual = elegido.value
  if (!actual) return
  const quitado = cambiar((d) => {
    if(actual.tipo==='estanteria' && estacion.value.length===2) agrupar(estacion.value,null)
    d.estanterias = d.estanterias.filter((e) => e.id !== actual.pieza.id)
    d.zonas = d.zonas.filter((z) => z.id !== actual.pieza.id)
    if (actual.tipo === 'sector') {
      d.sectores = d.sectores.filter((s) => s.id !== actual.pieza.id)
      for (const e of d.estanterias) if (e.sectorId === actual.pieza.id) e.sectorId = null
    }
  })
  if (quitado) seleccion.value = null
}

/** Un campo del panel: se aplica al salir del campo o con Enter, como un solo cambio. */
function posicion(e: Estanteria, clave: 'x' | 'y' | 'rotacion', input: HTMLInputElement) {
  const anterior = e[clave]
  const valor = numero(input.value)
  let v = clave === 'rotacion' ? normalizarGiro(valor) : valor
  if (clave!=='rotacion' && grupoActivo(e).length>1) {
    const ok=input.value.trim() && Number.isFinite(v) && anterior!==v && desplazar(e,{x:e.x,y:e.y,[clave]:v})
    input.value=textoCm(ok?v:anterior)
    return
  }
  if (!libre.value && clave !== 'rotacion' && Number.isFinite(valor) && doc.value) {
    const destino = { x:e.x, y:e.y, [clave]:valor }
    v = mover(espacioMueble(doc.value,e),e,destino,0,false).punto[clave]
  }
  if (!input.value.trim() || !Number.isFinite(v) || anterior === v || !cambiar(() => { e[clave] = v }, libre.value))
    input.value = textoCm(anterior)
  else input.value = textoCm(v)
}

function campo<T extends object>(pieza: T, clave: keyof T, texto: string, opciones: { entero?: boolean; minimo?: number; grilla?: boolean } = {}) {
  let valor = numero(texto)
  if (!Number.isFinite(valor)) return
  if (opciones.entero) valor = Math.round(valor)
  if (opciones.minimo !== undefined && valor < opciones.minimo) valor = opciones.minimo
  if (clave === 'rotacion') valor = normalizarGiro(valor)
  else if (opciones.grilla) valor = ajustar(valor, 0.01)
  if ((pieza[clave] as unknown) === valor) return
  cambiar(() => { (pieza as Record<keyof T, unknown>)[clave] = valor })
}

function texto<T extends object>(pieza: T, clave: keyof T, valor: string) {
  if ((pieza[clave] as unknown) === valor) return
  cambiar(() => { (pieza as Record<keyof T, unknown>)[clave] = valor })
}

function codigoZona(z: Zona, valor: string) {
  texto(z, 'codigo', valor.trim().toUpperCase().replace(/\s+/g, '-'))
}

/** El código de la ubicación del sector (para guardar «en el sector»). Vacío: la API conserva el que tenía o genera uno. */
function codigoSector(s: Sector, valor: string) {
  const nuevo = valor.trim().toUpperCase().replace(/\s+/g, '-') || null
  if ((s.codigo ?? null) !== nuevo) cambiar(() => { s.codigo = nuevo })
}

function sectorDe(e: Estanteria, id: string) {
  const valor = id || null
  if (e.sectorId !== valor) cambiar(() => { e.sectorId = valor })
}

// ——— Arrastrar ———
const recuperacion = ref<Estanteria | null>(null)
function corregir() {
  const datos = recuperacion.value
  const e = doc.value?.estanterias.find(p => p.id === datos?.id)
  if (!datos || !e) return
  const { x, y, ancho, profundidad, rotacion } = datos
  if (![x, y, ancho, profundidad, rotacion].every(Number.isFinite) || ancho <= 0 || profundidad <= 0 || ancho > 50 || profundidad > 50)
    return advertir('Completá las coordenadas, el giro y ambas medidas positivas de hasta 50 m.')
  if (cambiar(() => Object.assign(e, { x, y, ancho, profundidad, rotacion: normalizarGiro(rotacion) })))
    recuperacion.value = null
}
const libre = ref(true)
const iman = ref(true)
const movimiento = shallowRef<PreviaMovimiento | null>(null)
let espacio: Espacio | null = null
let antesDeArrastrar: Documento | null = null
let origen: Punto = { x: 0, y: 0 }
function arrastreInicio(id: string) {
  const p = [...(doc.value?.estanterias ?? []), ...(doc.value?.sectores ?? []), ...(doc.value?.zonas ?? [])].find((x) => x.id === id)
  if (!p || !doc.value) return
  const mueble = doc.value.estanterias.find(e => e.id === id)
  if(mueble && grupoActivo(mueble).some(p=>fijos.value.has(p.id))) {
    advertir('La selección contiene un mueble bloqueado.')
    return
  }
  espacio = mueble ? (libre.value ? preparar(perimetro(doc.value.plano),mueble) : espacioMueble(doc.value, mueble)) : null
  antesDeArrastrar = espacio ? null : copia(doc.value)
  origen = { x: p.x, y: p.y }
}
function arrastre(_id: string, dx: number, dy: number) {
  const actual = elegido.value
  if (espacio) {
    const lider=doc.value?.estanterias.find(e=>e.id===_id)
    const miembros=lider?grupoActivo(lider):[]
    const imanMuebles=magnetico.value && miembros.length ? magnetismo(doc.value!.estanterias,miembros,{x:dx,y:dy}):null
    if(imanMuebles) { dx=imanMuebles.ajuste.x; dy=imanMuebles.ajuste.y }
    const destino={x:origen.x+dx,y:origen.y+dy}
    if(miembros.length>1) {
      const grupo=new Map(miembros.map(p=>[p.id,{x:p.x+dx,y:p.y+dy}]))
      movimiento.value={id:_id,...destino,guias:imanMuebles?.guias??[],grupo}
      return
    }
    const { punto, guias } = mover(espacio, libre.value ? destino : movimiento.value ?? origen, destino, iman.value ? AJUSTE_METROS : 0)
    if(imanMuebles && Math.hypot(punto.x-destino.x,punto.y-destino.y)<1e-8) guias.push(...imanMuebles.guias)
    movimiento.value = { id: _id, x: punto.x, y: punto.y, guias }
    return
  }
  if (!actual || !antesDeArrastrar) return
  actual.pieza.x = ajustar(origen.x + dx)
  actual.pieza.y = ajustar(origen.y + dy)
}
function arrastreFin(_id: string, movido: boolean, cancelado = false) {
  const fin = movimiento.value
  movimiento.value = null
  espacio = null
  const e = doc.value?.estanterias.find(e => e.id === _id)
  if (movido && antesDeArrastrar) {
    // Zonas y sectores cambian durante el gesto. Los muebles solo muestran una previsualización.
    if (cancelado) doc.value = antesDeArrastrar
    else historial.registrar(antesDeArrastrar)
  }
  if (!cancelado && movido && fin && e && (e.x !== fin.x || e.y !== fin.y)) desplazar(e,fin)
  antesDeArrastrar = null
}

// ——— Croquis y escala ———
const archivo = ref<HTMLInputElement | null>(null)
const subiendo = ref(false)
async function subirCroquis(e: Event) {
  const f = (e.target as HTMLInputElement).files?.[0]
  ;(e.target as HTMLInputElement).value = ''
  if (!f || !doc.value) return
  if (f.size > MAXIMO_ORIGINAL) { toast.add({ severity: 'warn', summary: 'El archivo pesa más de 50 MB. Exportalo con menos resolución.', life: 5000 }); return }
  subiendo.value = true
  try {
    // Derecha (aunque la foto venga girada), con el lado mayor limitado y sin los datos de la cámara.
    const imagen = await enderezar(f)
    if (imagen.size > MAXIMO_BYTES) { toast.add({ severity: 'warn', summary: 'Aun achicada, la imagen pesa más de 10 MB.', life: 5000 }); return }
    const { data } = await http.put('/deposito/croquis', imagen, {
      params: { plantaId, version: version.value }, headers: { 'Content-Type': imagen.type || 'application/octet-stream' }, timeout: 120000,
    })
    croquis.value = { tipo: data.tipo, anchoPx: data.anchoPx, altoPx: data.altoPx, huella: data.huella }
    aplicarCambioDeCroquis(data.version, { croquisEscala: data.escala, croquisX: data.x, croquisY: data.y })
    toast.add({ severity: 'success', summary: 'Croquis cargado. Ahora fijá la escala con una medida real.', life: 5000 })
  } catch (error) {
    if (esVersionVieja(error)) conflicto.value = true
    else toast.add({ severity: 'error', summary: error instanceof AxiosError ? mensajeError(error) : (error as Error).message, life: 6000 })
  } finally {
    subiendo.value = false
  }
}

/**
 * La API ya guardó el croquis nuevo y subió la versión. La escala y la posición nuevas pasan a todo: lo que se ve, lo
 * guardado y cada estado del historial, para que deshacer no le ponga a la imagen nueva la escala de la anterior.
 */
function aplicarCambioDeCroquis(nuevaVersion: number, apoyo: Partial<Documento['plano']> = {}) {
  version.value = nuevaVersion
  if (!doc.value) return
  Object.assign(doc.value.plano, apoyo)
  const base = JSON.parse(guardado.value) as Documento
  Object.assign(base.plano, apoyo)
  guardado.value = JSON.stringify(base)
  historial.ajustarTodos((d) => Object.assign(d.plano, apoyo))
}

const esVersionVieja = (error: unknown) =>
  error instanceof AxiosError && error.response?.status === 409 && error.response.data?.motivo === 'version'

async function quitarCroquis() {
  if (!window.confirm('¿Quitar el croquis? Lo dibujado no se toca.')) return
  try {
    const { data } = await http.delete('/deposito/croquis', { params: { plantaId, version: version.value } })
    croquis.value = null
    aplicarCambioDeCroquis(data.version)
  } catch (error) {
    if (esVersionVieja(error)) conflicto.value = true
    else toast.add({ severity: 'error', summary: mensajeError(error), life: 6000 })
  }
}
const modo = ref<'normal' | 'escala' | 'contorno'>('normal')
watch(modo,()=>{herramienta.value=null;regla.value=[]})
const puntos = ref<Punto[]>([])
const distancia = ref('')
const pidiendoDistancia = ref(false)
function empezarEscala() {
  modo.value = 'escala'
  puntos.value = []
  seleccion.value = null
}
function cancelarEscala() {
  modo.value = 'normal'
  puntos.value = []
  pidiendoDistancia.value = false
}
function marcarPunto(p: Punto) {
  puntos.value = [...puntos.value.slice(-1), p].slice(-2)
  if (puntos.value.length === 2) { distancia.value = ''; pidiendoDistancia.value = true }
}
function aplicarEscala() {
  const [p1, p2] = puntos.value
  try {
    const nuevo = calibrar({ x: doc.value!.plano.croquisX, y: doc.value!.plano.croquisY, escala: doc.value!.plano.croquisEscala }, p1!, p2!, numero(distancia.value))
    cambiar((d) => Object.assign(d.plano, { croquisEscala: nuevo.escala, croquisX: ajustar(nuevo.x, 0.001), croquisY: ajustar(nuevo.y, 0.001) }))
    cancelarEscala()
    toast.add({ severity: 'success', summary: 'Escala fijada. Si el croquis no coincide con el plano, usá «Medidas del croquis».', life: 5000 })
  } catch (error) {
    toast.add({ severity: 'warn', summary: (error as Error).message, life: 4000 })
  }
}
function usarMedidasCroquis() {
  const c = croquis.value
  if (!c) return
  cambiar((d) => Object.assign(d.plano, {
    ancho: ajustar(c.anchoPx * d.plano.croquisEscala), largo: ajustar(c.altoPx * d.plano.croquisEscala), croquisX: 0, croquisY: 0,
  }))
}

// ——— Contorno ———
const verticeElegido = ref<number | null>(null)
const paredes = computed(() => (doc.value?.plano.contorno ? largosDeParedes(doc.value.plano.contorno) : []))
const errorDelContorno = computed(() => (doc.value?.plano.contorno ? errorContorno(doc.value.plano.contorno) : null))

/** Pone el contorno: el ancho y el largo salen de sus puntos. Sin contorno vuelve a ser el rectángulo. */
function ponerContorno(d: Documento, puntos: Punto[] | null) {
  d.plano.contorno = puntos
  if (puntos?.length) Object.assign(d.plano, limites(puntos))
}

function empezarContorno() {
  if (modo.value === 'escala') cancelarEscala()
  // Sin contorno, se arranca del rectángulo de ahora: cuatro puntos para mover.
  if (doc.value && !doc.value.plano.contorno?.length) cambiar((d) => ponerContorno(d, formaDelPlano(d.plano).map((p) => ({ ...p }))))
  modo.value = 'contorno'
  seleccion.value = null
  verticeElegido.value = null
}
function terminarContorno() {
  modo.value = 'normal'
  verticeElegido.value = null
}
function volverAlRectangulo() {
  if (!window.confirm('¿Volver al rectángulo? El contorno se borra (se puede deshacer).')) return
  cambiar((d) => ponerContorno(d, null))
  terminarContorno()
}

let antesDelVertice: Documento | null = null
function verticeInicio() {
  if (doc.value) antesDelVertice = copia(doc.value)
}
/** Arrastrando, de a 5 cm y nunca debajo de 0. Las medidas exactas se escriben en la tabla. */
function moverVertice(i: number, p: Punto) {
  const d = doc.value
  if (!d?.plano.contorno || !antesDelVertice) return
  d.plano.contorno[i] = { x: Math.max(0, ajustar(p.x, 0.05)), y: Math.max(0, ajustar(p.y, 0.05)) }
  Object.assign(d.plano, limites(d.plano.contorno))
}
function verticeFin(_i: number, movido: boolean) {
  if (movido && antesDelVertice && doc.value) {
    if (aceptar(antesDelVertice, doc.value)) historial.registrar(antesDelVertice)
    else doc.value = antesDelVertice
  }
  antesDelVertice = null
}
function agregarVertice(lado: number) {
  cambiar((d) => ponerContorno(d, partirLado(d.plano.contorno!, lado)))
  verticeElegido.value = lado + 1
}
function quitarVertice(i: number | null) {
  const c = doc.value?.plano.contorno
  if (i === null || !c) return
  if (c.length <= MINIMO_PUNTOS) { toast.add({ severity: 'warn', summary: `El contorno necesita al menos ${MINIMO_PUNTOS} puntos.`, life: 3000 }); return }
  cambiar((d) => ponerContorno(d, d.plano.contorno!.filter((_, k) => k !== i)))
  verticeElegido.value = null
}
/** Una celda de la tabla, al milímetro. */
function coordenada(i: number, eje: 'x' | 'y', texto: string) {
  const valor = numero(texto)
  const c = doc.value?.plano.contorno
  if (!c || !Number.isFinite(valor) || valor < 0 || redondear(valor) === c[i]![eje]) return
  cambiar((d) => ponerContorno(d, d.plano.contorno!.map((p, k) => (k === i ? { ...p, [eje]: redondear(valor) } : p))))
}

import { leerDxf, calibrarDxf, contornosDxf } from '@/deposito/dxf'
import { errorHuecos } from '@/deposito/perimetro'
const dxf = shallowRef<ReturnType<typeof leerDxf>>()
const capasDxf = ref<string[]>([])
const escalaDxf = ref('')
const exteriorDxf = ref(0)
const huecosDxf = ref<number[]>([])
const dibujo = computed(() => contornosDxf(dxf.value?.trazos ?? [], capasDxf.value))
watch(dibujo, () => { exteriorDxf.value = 0; huecosDxf.value = [] })
watch(exteriorDxf, () => { huecosDxf.value = [] })
const previoDxf = computed(() => {
  const figuras = dibujo.value.figuras
  const exterior = figuras[exteriorDxf.value]
  if (!exterior) return null
  const factor = numero(escalaDxf.value)
  const escalaValida = factor > 0 && Number.isFinite(factor)
  const interiores = figuras.filter((_,i) => huecosDxf.value.includes(i))
  const {contorno, exclusiones} = calibrarDxf(exterior, interiores, escalaValida ? factor : 1)
  const todas = [...(doc.value?.plano.exclusiones ?? []), ...exclusiones]
  const medidas = limites(contorno)
  const error = !escalaValida ? 'Indicá cuántos metros representa una unidad del dibujo.'
    : errorContorno(contorno) || errorHuecos({ ...medidas, contorno, exclusiones: todas })
  return { contorno, exclusiones, todas, medidas, error }
})
function aplicarDxf() {
  const previo = previoDxf.value
  if (!editable.value || !previo || previo.error) return
  if (!doc.value) crearPlano()
  if (doc.value && aplicarContornoImportado(previo.contorno, previo.exclusiones)) {
    vista.value = '2d'
    dxf.value = undefined
  }
}
const ImportarRaster=defineAsyncComponent(()=>import('@/deposito/ImportarRaster.vue'))
const imagenPlano=shallowRef<HTMLCanvasElement>()
const paginasRaster=ref<number[]>([])
const paginaActual=ref(0)
const archivoRaster=shallowRef<File>()
const permiteImagen=computed(()=>plantaLista.value && puedeEditar.value && edicion.value && plantaActual()===plantaId)
async function verPagina(n:number){
  if(!archivoRaster.value)return
  try{
    const {paginaRaster}=await import('@/deposito/pdf')
    imagenPlano.value=await paginaRaster(archivoRaster.value,n)
    paginaActual.value=n
    mostrandoPdf.value=false
  }catch{advertir('No se pudo leer la imagen de la página.')}
}
function aplicarImagen(contorno:Punto[],exclusiones:Punto[][]){
  if(!permiteImagen.value)return
  const inicial=!doc.value
  if(inicial)crearPlano()
  if(!doc.value)return
  if(!aplicarContornoImportado(contorno,exclusiones,true)){
    if(inicial)doc.value=null
    return
  }
  imagenPlano.value=undefined
  vista.value='2d'
  if(esCelular.value){modo.value='normal';opcionesMoviles.value=true}
}
const entradaPdf = ref<HTMLInputElement>()
const leyendoPdf = ref(false)
const figuras = ref<Figura[]>([])
const indiceFigura = ref(0)
const superficiePdf = ref('')
const mostrandoPdf = ref(false)
function elegirFigura(i: number) {
  indiceFigura.value = i
  superficiePdf.value = String(figuras.value[i]?.superficie ?? '').replace('.', ',')
}
function girarPdf(giro: Giro) {
  const figura = figuras.value[indiceFigura.value]
  if (figura) figura.puntos = girarContorno(figura.puntos, giro)
}

function girarPlano(giro: Giro) {
  if (!editable.value || croquis.value || modo.value === 'escala') return
  cambiar(d => girarDocumento(d, giro))
  window.setTimeout(() => plano.value?.encuadrar())
}

const puntosPdf = computed(() => escalar(figuras.value[indiceFigura.value]?.puntos ?? [], numero(superficiePdf.value)))
const errorPdf = computed(() => puntosPdf.value.length ? errorContorno(puntosPdf.value) : 'Indicá la superficie en m².')
async function abrirPdf() {
  const input = entradaPdf.value
  const file = input?.files?.[0]
  if (!input || !file || !permiteImagen.value) return
  input.value = ''
  leyendoPdf.value = true
  try {
    paginasRaster.value=[]
    archivoRaster.value=undefined
    if(file.size>MAXIMO_ORIGINAL)throw new Error('El archivo supera los 50 MB.')
    if(/\.(png|jpe?g|webp)$/i.test(file.name)){
      const {imagenRaster}=await import('@/deposito/raster')
      imagenPlano.value=await imagenRaster(file)
      return
    }
    if (/\.dxf$/i.test(file.name)) {
      if (file.size > 10 * 1024 * 1024) throw new Error('El DXF supera los 10 MB. Exportá solo las capas necesarias.')
      const datos = leerDxf(await file.text())
      capasDxf.value = datos.capas.slice()
      escalaDxf.value = String(datos.unidad?.[1] ?? '')
      dxf.value = datos
      return
    }
    const { leerPdf } = await import('@/deposito/pdf')
    figuras.value = await leerPdf(file,paginasRaster.value)
    if(paginasRaster.value.length){
      archivoRaster.value=file
      if(!figuras.value.length || esCelular.value)return await verPagina(paginasRaster.value[0]!)
    }
    if(esCelular.value)throw new Error('Para importar un PDF vectorial usá el editor de escritorio o tablet.')
    if (!figuras.value.length) throw new Error('No encontré contornos vectoriales cerrados. Para un escaneo, usá una imagen como croquis.')
    elegirFigura(0)
    mostrandoPdf.value = true
  } catch (e) {
    toast.add({ severity: 'warn', summary: 'No se pudo importar el plano', detail: e instanceof Error ? e.message : 'Revisá el PDF.', life: 8000 })
  } finally {
    leyendoPdf.value = false
  }
}
function aplicarPdf() {
  if (errorPdf.value || !editable.value) return
  if (!doc.value) crearPlano()
  if (!doc.value) return
  vista.value = '2d'
  textoPegado.value = escribirPuntos(puntosPdf.value)
  if (aplicarPegado()) mostrandoPdf.value = false
}

// Pegar puntos: se ve antes de aplicar.
const pegando = ref(false)
const textoPegado = ref('')
const pegado = computed(() => leerPuntos(textoPegado.value))
const errorPegado = computed(() => {
  if (pegado.value.errores.length) return null
  return pegado.value.puntos.length ? errorContorno(pegado.value.puntos) : null
})
const puedeAplicarPegado = computed(() => pegado.value.puntos.length > 0 && !pegado.value.errores.length && !errorPegado.value)
const huecosVisibles = ref(false)
const textoHuecos = ref('')
function abrirHuecos() {
  textoHuecos.value = (doc.value?.plano.exclusiones ?? []).map(escribirPuntos).join('\n\n')
  huecosVisibles.value = true
}
function aplicarHuecos() {
  const bloques = textoHuecos.value.trim().split(/\n\s*\n/).filter(Boolean).map(leerPuntos)
  if (bloques.some(b => b.errores.length)) return advertir('Revisá las coordenadas de las exclusiones.')
  if (cambiar(d => { d.plano.exclusiones = bloques.length ? bloques.map(b => b.puntos) : null }))
    huecosVisibles.value = false
}
function abrirPegar() {
  textoPegado.value = doc.value?.plano.contorno ? escribirPuntos(doc.value.plano.contorno) : ''
  pegando.value = true
}
function aplicarPegado() {
  if (!puedeAplicarPegado.value) return
  return aplicarContornoImportado(pegado.value.puntos)
}
function aplicarContornoImportado(puntos: Punto[], huecos: Punto[][] = [], imagen=false) {
  if (!cambiar(d => {
    ponerContorno(d, puntos)
    if (huecos.length) d.plano.exclusiones = [...(d.plano.exclusiones ?? []), ...huecos]
  },false,imagen)) return
  pegando.value = false
  modo.value = 'contorno'
  seleccion.value = null
  window.setTimeout(() => plano.value?.encuadrar())
  toast.add({ severity: 'success', summary: `Contorno de ${puntos.length} puntos aplicado`, detail: 'Revisá el largo de cada pared contra la cinta.', life: 5000 })
  return true
}
/** La vista previa en miniatura, en metros. */
const cajaPegado = computed(() => {
  const p = pegado.value.puntos
  if (!p.length) return null
  const [xs, ys] = [p.map((q) => q.x), p.map((q) => q.y)]
  const [x0, y0, x1, y1] = [Math.min(...xs), Math.min(...ys), Math.max(...xs), Math.max(...ys)]
  const m = Math.max(x1 - x0, y1 - y0, 1) * 0.08
  return { viewBox: `${x0 - m} ${y0 - m} ${x1 - x0 + 2 * m} ${y1 - y0 + 2 * m}`, trazo: Math.max(x1 - x0, y1 - y0, 1) / 150, camino: `M ${p.map((q) => `${q.x} ${q.y}`).join(' L ')} Z` }
})
// ——— Guardar ———
const guardando = ref(false)
const conflicto = ref(false)
const reimprimir = ref<{ anterior: string; nuevo: string | null }[] | null>(null)
/** Ubicaciones con mercadería: las que cambian de código (se avisa) y las que quedarían inactivas (no se guarda). */
interface ConStock { codigo: string; nuevo: string | null; articulo: string; nombre: string; talle: string | null; color: string | null; cantidad: number }
const conStock = ref<ConStock[]>([])
const fijasPerdidas = ref<{ nombre: string; talle: string | null; color: string | null; ubicacion: string }[]>([])
const bloqueoStock = ref<ConStock[] | null>(null)
const verArticulo = (s: { nombre: string; talle: string | null; color: string | null }) => [s.nombre, s.talle, s.color].filter(Boolean).join(' ')
async function guardar(confirmarReimpresion = false) {
  if (tramosInvalidos.value || !doc.value || bloqueos.value.length || pendienteUtil.value || guardando.value) return
  for (const e of doc.value.estanterias) {
    for (const u of utiles) confirmarUtil(e, u.clave)
  }
  const enviado = JSON.stringify(doc.value)
  guardando.value = true
  try {
    const { data } = await http.put('/deposito', { version: version.value, confirmarReimpresion, ...JSON.parse(enviado) },{params:{plantaId}})
    version.value = data.version
    guardado.value = enviado
    // Deshacer el alta guardada retira la pieza sin borrar su ubicación ni su saldo.
    const persistidos = (JSON.parse(enviado) as Documento).contenedores ?? []
    if (persistidos.length) historial.ajustarTodos(d => {
      const ids = new Set(d.contenedores?.map(c => c.id))
      for (const c of persistidos) {
        if (!ids.has(c.id)) (d.contenedores ??= []).push({ ...c, destino: null, x: 0, z: 0 })
      }
    })
    reimprimir.value = null
    const partes = [[data.nuevas, 'ubicaciones nuevas'], [data.actualizadas, 'actualizadas'], [data.inactivas, 'dadas de baja']].filter(([n]) => n > 0).map(([n, t]) => `${n} ${t}`)
    toast.add({ severity: 'success', summary: 'Plano guardado', detail: partes.join(', ') || undefined, life: 4000 })
  } catch (error) {
    const r = error instanceof AxiosError ? error.response : undefined
    if (r?.status === 409 && r.data?.motivo === 'reimprimir') {
      reimprimir.value = r.data.etiquetas
      conStock.value = r.data.stock ?? []
      fijasPerdidas.value = r.data.fijas ?? []
    } else if (r?.status === 409 && r.data?.motivo === 'stock') { reimprimir.value = null; bloqueoStock.value = r.data.stock }
    else if (esVersionVieja(error)) conflicto.value = true
    else toast.add({ severity: 'error', summary: 'No se guardó', detail: mensajeError(error), life: 8000 })
  } finally {
    guardando.value = false
  }
}

async function descartarYRecargar() {
  conflicto.value = false
  guardado.value = doc.value ? JSON.stringify(doc.value) : ''
  await cargar()
}

// ——— Teclado ———
function teclado(e: KeyboardEvent) {
  if(e.key==='Escape' && opcionesMoviles.value) {opcionesMoviles.value=false;return}
  if(e.key==='Escape' && completa.value && !tamano.value && modo.value==='normal') {completa.value=false;return}
  if (tamano.value) {
    if (e.key === 'Escape') plano.value?.cancelarTamano()
    e.preventDefault()
    return
  }
  if (!doc.value) return
  const destino = e.target as HTMLElement
  if (destino.closest('input, textarea, select, [contenteditable], .p-dialog')) return
  const control = e.ctrlKey || e.metaKey
  if(e.key==='Escape' && (herramienta.value || regla.value.length || adicionales.value.length)) {
    regla.value=[];herramienta.value=null;seleccionarVarios([]);return
  }
  if(modo.value==='normal' && !control && !e.altKey) {
    if(e.key==='/') {e.preventDefault(); (vista.value==='2d'?entradaRapida.value:document.getElementById('b3d-codigo'))?.focus();return}
    if(e.key.toLowerCase()==='m' && vista.value==='2d') {alternarHerramienta('medir');return}
    if(e.key.toLowerCase()==='b' && editable.value) {alternarBloqueo();return}
  }
  if(!editable.value) return
  if (control && e.key.toLowerCase() === 'z' && !e.shiftKey) { e.preventDefault(); deshacer() }
  else if (control && (e.key.toLowerCase() === 'y' || (e.key.toLowerCase() === 'z' && e.shiftKey))) { e.preventDefault(); rehacer() }
  else if (control && e.key.toLowerCase() === 's') { e.preventDefault(); void guardar() }
  else if (control && e.key.toLowerCase() === 'd') { e.preventDefault(); duplicar() }
  else if (modo.value === 'contorno' && (e.key === 'Delete' || e.key === 'Backspace')) { if (verticeElegido.value !== null) { e.preventDefault(); quitarVertice(verticeElegido.value) } }
  else if (modo.value === 'contorno' && e.key === 'Escape') terminarContorno()
  else if (modo.value === 'contorno') return
  else if (e.key === 'Delete' || e.key === 'Backspace') { if (elegido.value) { e.preventDefault(); quitar() } }
  else if (e.key.toLowerCase() === 'r' && !control) girar(e.shiftKey ? -90 : 90)
  else if (e.key === 'Escape') { if (modo.value === 'escala') cancelarEscala(); else seleccion.value = null }
  else if (e.key.startsWith('Arrow') && elegido.value) {
    e.preventDefault()
    const paso = e.shiftKey ? 1 : 0.1
    const [dx, dy] = ({ ArrowLeft: [-paso, 0], ArrowRight: [paso, 0], ArrowUp: [0, -paso], ArrowDown: [0, paso] } as Record<string, [number, number]>)[e.key] ?? [0, 0]
    const p = elegido.value.pieza
    if ('profundidad' in p && doc.value) {
      const destino = { x: p.x + dx, y: p.y + dy }
      const punto = libre.value || grupoActivo(p).length>1 ? destino : mover(espacioMueble(doc.value, p), p, destino, 0).punto
      if (punto.x !== p.x || punto.y !== p.y) desplazar(p,punto)
      return
    }
    cambiar(() => { p.x = ajustar(p.x + dx); p.y = ajustar(p.y + dy) })
  }
}

// ——— Salir con cambios ———
const avisarAlCerrar = (e: BeforeUnloadEvent) => { if (sinGuardar.value) { e.preventDefault(); e.returnValue = '' } }
onBeforeRouteLeave(() => !sinGuardar.value || window.confirm('Hay cambios en el plano sin guardar. ¿Salir igual y perderlos?'))

onMounted(() => {
  void cargar()
  window.addEventListener('keydown', teclado)
  window.addEventListener('beforeunload', avisarAlCerrar)
  window.addEventListener('resize', alCambiarTamano)
  ventana?.addEventListener('resize', programarAjuste)
  ventana?.addEventListener('scroll', programarAjuste)
  window.addEventListener('pagehide', alOcultarPagina)
})
onBeforeUnmount(() => {
  window.removeEventListener('keydown', teclado)
  window.removeEventListener('beforeunload', avisarAlCerrar)
  window.removeEventListener('resize', alCambiarTamano)
  ventana?.removeEventListener('resize', programarAjuste)
  ventana?.removeEventListener('scroll', programarAjuste)
  cancelAnimationFrame(cuadro)
  window.removeEventListener('pagehide', alOcultarPagina)
  marcarSinGuardar(false)
})

const fmt = (n: number) => n.toLocaleString('es-AR', { maximumFractionDigits: 3 })
const rangoCodigos = (e: Estanteria) => {
  const primero = codigoUbicacion(e, 1, 1)
  const ultimo = codigoUbicacion(e, e.niveles, e.posicionesPorNivel)
  return primero === ultimo ? primero : `${primero} a ${ultimo}`
}
</script>

<template>
  <Dialog :visible="!!recuperacion" modal header="Corregir mueble fuera del plano" @update:visible="recuperacion = null">
    <div v-if="recuperacion" class="grilla-campos">
      <label v-for="k in (['x','y','rotacion','ancho','profundidad'] as const)" :key="k">
        {{ ({ x: 'X (m)', y: 'Y (m)', rotacion: 'Giro (°)', ancho: 'Largo (m)', profundidad: 'Profundidad (m)' })[k] }}
        <input v-model.number="recuperacion[k]" class="p-inputtext" type="number" step="any" />
      </label>
      <Button label="Aplicar corrección" @click="corregir" />
    </div>
  </Dialog>
  <Dialog v-model:visible="huecosVisibles" modal header="Áreas excluidas">
    <p>Ingresá X e Y en metros separadas por punto y coma, un punto por línea. Separá polígonos con una línea vacía.</p>
    <textarea v-model="textoHuecos" rows="10" style="width:100%" aria-label="Puntos excluidos" placeholder="2;2&#10;4;2&#10;4;4&#10;2;4" />
    <Button label="Aplicar exclusiones" @click="aplicarHuecos" />
  </Dialog>
  <div class="deposito" :class="{movil:esCelular && doc,completa, escribiendo: ajusteBusqueda}"
       :style="ajusteBusqueda" @focusin="enfocarCampo" @focusout="programarAjuste" @keydown.esc="opcionesMoviles=false">
    <div v-if="esCelular && doc" class="barra-movil">
      <div class="alternar" role="group" aria-label="Vista">
        <Button label="2D" size="small" :severity="vista==='2d'?undefined:'secondary'" :aria-pressed="vista==='2d'" @click="verEn('2d')"/>
        <Button label="3D" size="small" :severity="vista==='3d'?undefined:'secondary'" :aria-pressed="vista==='3d'" @click="verEn('3d')"/>
      </div>
      <div ref="destinoBuscador" class="busqueda-movil">
        <form v-if="vista==='2d'" @submit.prevent="buscarRapido" role="search" class="rapida">
          <input ref="entradaRapida" aria-label="Buscar mueble o ubicación" placeholder="Buscar código" v-model="consultaRapida" enterkeyhint="search" autocomplete="off"/>
          <button type="submit" aria-label="Buscar código"><i class="pi pi-search"/></button>
        </form>
      </div>
      <Button :aria-label="completa?'Salir de pantalla completa':'Pantalla completa'" :icon="completa?'pi pi-window-minimize':'pi pi-window-maximize'" text @click="cambiarPantalla"/>
      <Button id="boton-opciones-movil" aria-label="Opciones del plano" icon="pi pi-ellipsis-v" :aria-expanded="opcionesMoviles" text @click="opcionesMoviles=!opcionesMoviles"/>
    </div>
    <button v-if="esCelular && opcionesMoviles" class="fondo-opciones" aria-label="Cerrar opciones" @click="opcionesMoviles=false"/>
    <div class="encabezado" v-show="!esCelular || !doc || opcionesMoviles">
      <div class="datos-plano">
        <h1>Plano del depósito</h1>
        <Plantas :cargando="cargando" @lista="listarPlanta" :editar="puedeEditar" :pendiente="sinGuardar"/>
        <p class="nota">
          <template v-if="doc">{{ doc.plano.nombre }} · <span v-if="mostrarMedidas">{{ fmt(doc.plano.ancho) }} × {{ fmt(doc.plano.largo) }} m · </span>{{ doc.estanterias.length }} muebles y {{ totalUbicaciones }} ubicaciones.</template>
          <template v-else-if="!cargando">Todavía no se dibujó el plano.</template>
          <template v-else>&nbsp;</template>
        </p>
      </div>
      <div v-if="esCelular && doc" ref="destinoCamaras" class="camaras-moviles"/>
      <div class="acciones-encabezado">
        <Button v-if="doc && modo==='normal'" label="Validar plano" icon="pi pi-check-square" size="small" severity="secondary" @click="revisando=true;opcionesMoviles=false" />
        <Button v-if="esCelular && doc && vista==='2d'" label="Ver todo" size="small" icon="pi pi-expand" severity="secondary" @click="plano?.encuadrar();opcionesMoviles=false"/>
        <Button v-if="esCelular && doc && vista==='2d'" label="Medir" size="small" icon="pi pi-arrows-h" severity="secondary" @click="alternarHerramienta('medir');opcionesMoviles=false"/>
        <Button v-if="doc && sesion.puede('stock.ver')" :label="verOcupacion?'Ocultar ocupación':'Ocupación'" icon="pi pi-chart-bar" size="small" severity="secondary" @click="verOcupacion=!verOcupacion;opcionesMoviles=false"/>
        <Button v-if="puedeEtiquetas && !cargando && version > 0" label="Etiquetas" icon="pi pi-print" severity="secondary" size="small" @click="irAEtiquetas" />
        <Button v-if="doc && !cargando && !errorCarga" :label="mostrarMedidas ? 'Ocultar medidas' : 'Mostrar medidas'"
          :icon="mostrarMedidas ? 'pi pi-eye-slash' : 'pi pi-eye'" size="small" severity="secondary" @click="alternarMedidas();opcionesMoviles=false" />
        <Button v-if="esCelular && permiteImagen && sinGuardar" label="Guardar plano" :loading="guardando" :disabled="conflicto || !!bloqueos.length" @click="guardar()"/>
        <input ref="entradaPdf" type="file" :accept="'.pdf,application/pdf,.png,.jpg,.jpeg,.webp'+(esCelular?'':',.dxf,application/dxf')" hidden @change="abrirPdf" />
        <Button v-if="(editable || esCelular && puedeEditar) && !cargando && !errorCarga && modo === 'normal'" :label="esCelular?'Importar PDF o imagen':'Importar PDF / DXF'" title="PDF, DXF, PNG, JPG o WebP" :disabled="!plantaLista" icon="pi pi-file-pdf" size="small" :loading="leyendoPdf" @click="entradaPdf?.click()" />
        <Button v-if="enDesarrollo && editable && !cargando" label="Plano de ejemplo" icon="pi pi-star" severity="secondary" size="small" text @click="cargarEjemplo" />
      </div>
    </div>

    <p v-if="cargando" class="nota">Cargando…</p>
    <Message v-else-if="errorCarga" severity="error">{{ errorCarga }}</Message>

    <!-- Sin plano todavía -->
    <template v-else-if="!doc">
      <form v-if="editable" class="formulario nuevo" @submit.prevent="crearPlano">
        <p class="nota">Empezá por las medidas del depósito. Después podés subir el croquis y dibujar encima, o dibujar directamente sobre el rectángulo.</p>
        <div class="campo"><label for="n-nombre">Nombre</label><InputText id="n-nombre" v-model="nuevo.nombre" maxlength="100" required /></div>
        <div class="tres">
          <div class="campo"><label for="n-ancho">Ancho (m)</label><InputText id="n-ancho" v-model="nuevo.ancho" inputmode="decimal" required /></div>
          <div class="campo"><label for="n-largo">Largo (m)</label><InputText id="n-largo" v-model="nuevo.largo" inputmode="decimal" required /></div>
          <div class="campo"><label for="n-alto">Alto (m)</label><InputText id="n-alto" v-model="nuevo.alto" inputmode="decimal" required /></div>
        </div>
        <div><Button type="submit" label="Empezar a dibujar" icon="pi pi-pencil" /></div>
      </form>
      <Message v-else-if="puedeEditar" severity="info">El plano se dibuja desde una computadora o una tablet.</Message>
      <Message v-else severity="info">Todavía no se dibujó el plano del depósito. Lo hace el encargado.</Message>
    </template>

    <template v-else>
      <Ocupacion v-if="verOcupacion && doc" :documento="doc" :version="version" :seleccion="seleccion"
        :configurar="editable && sesion.puede('stock.configurar')" @colores="coloresOcupacion=$event" @usar="usarMedidas"/>
      <Message v-if="conflicto" severity="error" :closable="false">
        Otra persona guardó el plano mientras lo editabas, y lo tuyo no se guardó.
        <Button label="Volver a abrir (descarta lo mío)" size="small" severity="danger" text @click="descartarYRecargar" />
      </Message>
      <div class="estado-movil" v-if="esCelular">
        <span><i class="pi pi-eye"/> Consulta</span>
        <span v-if="sinGuardar">Borrador sin guardar</span>
        <button v-if="herramienta==='medir'" @click="herramienta=null">Arrastrá para medir · Cancelar</button>
        <button v-if="regla.length===2" @click="regla=[]">{{fmt(Math.hypot(regla[1]!.x-regla[0]!.x,regla[1]!.y-regla[0]!.y))}} m ×</button>
      </div>

      <ContextMenu ref="menuPieza" :model="opcionesPieza"/>
      <div v-if="!esCelular" class="herramientas barra-vista" role="toolbar" aria-label="Herramientas del plano">
        <template v-if="modo==='normal'">
          <Button v-if="puedeEditar && !esCelular" size="small" :label="editable?'Edición':'Consulta'" :icon="editable?'pi pi-pencil':'pi pi-eye'"
            :title="editable?'Pasar a consulta sin perder el borrador':'Editar el plano'" :aria-pressed="editable"
            :disabled="!!movimiento || !!tamano || guardando" @click="edicion=!edicion"/>
          <strong v-else>Consulta</strong>
          <form v-if="vista==='2d'" @submit.prevent="buscarRapido" class="rapida" role="search">
            <input ref="entradaRapida" aria-label="Buscar mueble o ubicación" v-model="consultaRapida" placeholder="Mueble o ubicación (/)" />
            <Button icon="pi pi-search" type="submit" title="Buscar código (/)" aria-label="Buscar código" size="small" text/>
          </form>
          <template v-if="vista==='2d'">
            <Button icon="pi pi-stop" title="Selección rectangular (Mayús + arrastrar)" aria-label="Selección rectangular" size="small" :text="herramienta!=='rectangulo'" :aria-pressed="herramienta==='rectangulo'" @click="alternarHerramienta('rectangulo')"/>
            <Button icon="pi pi-arrows-h" title="Medir distancia (M)" aria-label="Medir distancia" size="small" :text="herramienta!=='medir'" :aria-pressed="herramienta==='medir'" @click="alternarHerramienta('medir')"/>
            <small v-if="herramienta">Arrastrá para {{herramienta==='medir'?'medir':'seleccionar'}} · Esc para cancelar</small>
            <button type="button" class="lectura" v-if="regla.length===2" @click="regla=[]" title="Quitar medición">{{fmt(Math.hypot(regla[1]!.x-regla[0]!.x,regla[1]!.y-regla[0]!.y))}} m ×</button>
          </template>
          <Button v-if="editable" icon="pi pi-arrows-alt" size="small" :text="!magnetico" :aria-pressed="magnetico" title="Ajustar a bordes y centros de muebles" aria-label="Ajustar a muebles" @click="magnetico=!magnetico"/>
          <strong class="seleccion" v-if="rackActual" role="status">{{codigoEstanteria(rackActual)}}{{conjunto.length>1?' · '+conjunto.length+' seleccionados':''}}{{fijo?' · Bloqueado':''}}</strong>
          <small v-else class="ayuda-seleccion">Ctrl + clic para sumar muebles</small>
          <Button v-if="rackActual && editable" size="small" text :icon="fijo?'pi pi-lock':'pi pi-lock-open'" :title="fijo?'Desbloquear (B)':'Bloquear en este navegador (B)'" :aria-label="fijo?'Desbloquear':'Bloquear'" @click="alternarBloqueo"/>
          <Button v-if="rackActual && editable" icon="pi pi-sliders-h" size="small" :text="!acciones" title="Alinear, distribuir y duplicar" aria-label="Organizar selección" :aria-expanded="acciones" @click="acciones=!acciones"/>
          <Button v-if="multiple" icon="pi pi-times" size="small" text title="Limpiar selección (Esc)" aria-label="Limpiar selección" @click="seleccionarVarios([])"/>
          <small v-if="!editable && sinGuardar" class="pendiente">Borrador sin guardar</small>
        </template>
        <template v-if="editable && (herramientasVisibles || modo!=='normal')">
          <SelectorMueble :pieza="rackActual" :contenedores="doc.contenedores??[]" :insertar="insertarPlantilla" @crear="agregarEstanteria" />
          <span class="alternar" role="group" aria-label="Editar selección">
            <Button icon="pi pi-copy" size="small" severity="secondary" text :disabled="!elegido" title="Duplicar (Ctrl+D)" aria-label="Duplicar" @click="duplicar" />
            <Button icon="pi pi-replay" size="small" severity="secondary" text :disabled="!elegido || fijo || multiple" title="Girar 90° a la izquierda (Mayús+R)" aria-label="Girar a la izquierda" @click="girar(-90)" />
            <Button icon="pi pi-refresh" size="small" severity="secondary" text :disabled="!elegido || fijo || multiple" title="Girar 90° a la derecha (R)" aria-label="Girar a la derecha" @click="girar(90)" />
            <Button icon="pi pi-trash" size="small" severity="danger" text :disabled="!elegido || fijo || multiple" title="Quitar (Supr)" aria-label="Quitar" @click="quitar" />
          </span>
          <label class="ajuste" title="Movimiento libre. Permite girar y pasar sobre otros muebles. Corregí la posición antes de guardar.">
            <input v-model="libre" type="checkbox" aria-label="Movimiento libre" />Libre
          </label>
          <label class="ajuste" title="Ajustar a paredes">
            <input v-model="iman" type="checkbox" aria-label="Ajustar a paredes" />Paredes
          </label>
          <strong style="position:fixed;bottom:2rem;left:2rem;z-index:10;background:white;padding:.5rem;pointer-events:none" v-if="movimiento?.guias.length" role="status">{{ movimiento.guias.length }} guía(s) · ajuste activo</strong>
          <Button v-if="modo==='normal'" id="mas-plano" icon="pi pi-ellipsis-h" size="small" :text="!opcionesPlano"
            title="Fila, sectores, zonas, giro del plano y exclusiones" aria-label="Más herramientas del plano"
            aria-controls="opciones-plano" :aria-expanded="opcionesPlano" @click="opcionesPlano=!opcionesPlano"
            @keydown.esc.stop="opcionesPlano=false" />
        </template>
        <span v-if="editable" class="alternar">
          <Button icon="pi pi-undo" size="small" severity="secondary" text :disabled="!historial.puedeDeshacer" title="Deshacer (Ctrl+Z)" aria-label="Deshacer" @click="deshacer" />
          <Button icon="pi pi-undo espejo" size="small" severity="secondary" text :disabled="!historial.puedeRehacer" title="Rehacer (Ctrl+Y)" aria-label="Rehacer" @click="rehacer" />
        </span>
        <Button v-if="editable && vista === '2d'" icon="pi pi-expand" size="small" severity="secondary" text title="Ver todo el plano" aria-label="Ver todo el plano" @click="plano?.encuadrar()" />
        <span class="alternar" role="group" aria-label="Vista">
          <Button label="2D" size="small" :severity="vista === '2d' ? undefined : 'secondary'" :aria-pressed="vista === '2d'" @click="verEn('2d')" />
          <Button label="3D" size="small" :severity="vista === '3d' ? undefined : 'secondary'" :aria-pressed="vista === '3d'" @click="verEn('3d')" />
        </span>
        <Button v-if="!editable && vista === '2d'" icon="pi pi-expand" label="Ver todo" size="small" severity="secondary" text @click="plano?.encuadrar()" />
        <span class="empuje"/>
        <template v-if="modo==='normal'">
          <Button :aria-label="completa?'Salir de pantalla completa':'Pantalla completa'" :icon="completa?'pi pi-window-minimize':'pi pi-window-maximize'" size="small" text @click="cambiarPantalla"/>
          <Button v-if="editable" :icon="herramientasVisibles?'pi pi-angle-up':'pi pi-angle-down'" size="small" text :title="herramientasVisibles?'Plegar herramientas':'Mostrar herramientas'" :aria-label="herramientasVisibles?'Plegar herramientas':'Mostrar herramientas'" :aria-expanded="herramientasVisibles" @click="herramientasVisibles=!herramientasVisibles"/>
          <Button v-if="editable||elegido" icon="pi pi-table" size="small" text :title="panelVisible?'Ocultar propiedades':'Mostrar propiedades'" :aria-label="panelVisible?'Ocultar propiedades':'Mostrar propiedades'" :aria-expanded="panelVisible" @click="panelVisible=!panelVisible"/>
        </template>
        <template v-if="editable">
          <span v-if="sinGuardar" class="pendiente">{{guardando?'Guardando…':'Sin guardar'}}</span>
          <small v-else-if="version>0">Guardado</small>
          <Button label="Guardar" icon="pi pi-save" size="small" :loading="guardando" :disabled="tramosInvalidos || !!pendienteUtil || !sinGuardar || bloqueos.length > 0 || conflicto" @click="guardar()" />
        </template>
      </div>
      <div v-if="editable" v-show="modo!=='normal' || (herramientasVisibles && opcionesPlano)"
        id="opciones-plano" class="herramientas orden" role="group" aria-label="Opciones del plano"
        @keydown.esc.stop="cerrarOpcionesPlano">
        <strong>Agregar</strong>
        <Button label="Fila" icon="pi pi-th-large" size="small" severity="secondary" title="Varios muebles iguales en fila, con números seguidos" @click="abrirFila" />
        <Button label="Sector" icon="pi pi-plus" size="small" severity="secondary" aria-haspopup="true" @click="menuSector?.toggle($event)" />
        <Menu ref="menuSector" :model="opcionesSector" popup />
        <Button label="Zona" icon="pi pi-plus" size="small" severity="secondary" aria-haspopup="true" @click="menuZona?.toggle($event)" />
        <Menu ref="menuZona" :model="opcionesZona" popup />
        <span class="separador" />
        <span class="alternar" role="group" aria-label="Girar plano completo" :title="croquis ? 'Quitá la imagen de fondo antes de girar el plano' : 'Gira el plano con todas sus piezas'">
          <Button label="Plano 90°" icon="pi pi-replay" size="small" severity="secondary" aria-label="Girar plano a la izquierda" :disabled="!!croquis || subiendo || modo === 'escala'" @click="girarPlano(-90)" />
          <Button icon="pi pi-refresh" size="small" severity="secondary" aria-label="Girar plano a la derecha" :disabled="!!croquis || subiendo || modo === 'escala'" @click="girarPlano(90)" />
        </span>
        <Button label="Exclusiones" size="small" severity="secondary" @click="abrirHuecos" />
      </div>
      <div v-if="editable && rackActual && acciones && modo==='normal'" class="herramientas orden">
        <label>Eje <select v-model="eje"><option value="x">Horizontal</option><option value="y">Vertical</option></select></label>
        <template v-if="multiple">
          <Button v-for="(texto,k) in etiquetasOrden" :key="k" :label="texto" :title="texto" size="small" severity="secondary" :disabled="hayBloqueo" @click="organizar(k)"/>
        </template>
        <small v-else>Sumá muebles con Ctrl + clic para alinear.</small>
        <label>Separación (m) <input id="distancia-muebles" inputmode="decimal" v-model="hueco"></label>
        <Button v-if="multiple" label="Separar" size="small" severity="secondary" :disabled="hayBloqueo" @click="organizar('separar')"/>
        <label>Copias <input type="number" min="1" max="50" id="copias" v-model.number="repeticiones"></label>
        <Button icon="pi pi-copy" label="Crear copias" size="small" severity="secondary" @click="duplicarVarios"/>
      </div>
      <small v-if="editable && bloqueos.some(a => a.tipo === 'superpuestas' || a.tipo === 'fuera')" role="status">Para guardar, separá los muebles y ubicalos dentro del área permitida.</small>

      <Message v-if="avisosRack.length" severity="warn" :closable="false">
        <strong>Distribución incompatible. El dibujo se ajusta al exterior sin cambiar las medidas guardadas.</strong>
        <div v-for="aviso in avisosRack" :key="aviso.texto">{{ aviso.texto }}</div>
      </Message>
      <Message v-if="pendienteUtil" severity="warn" :closable="false">
        Completá las medidas útiles de {{ codigoEstanteria(pendienteUtil) }} con valores mayores que cero.
        <Button label="Revisar" size="small" text @click="seleccion = pendienteUtil.id" />
      </Message>
      <Message v-if="modo === 'escala'" severity="info" :closable="false">
        {{ puntos.length === 0 ? 'Tocá el comienzo de una medida que conozcas (una pared, una puerta).' : 'Ahora tocá el final de esa medida.' }}
        <Button label="Cancelar" size="small" text @click="cancelarEscala" />
      </Message>

      <Message v-if="modo === 'contorno'" severity="info" :closable="false">
        Arrastrá los puntos para moverlos (de a 5 cm) o escribí las medidas en la tabla. Con el <strong>+</strong> en medio de una pared agregás un punto.
        <Button label="Listo" size="small" text @click="terminarContorno" />
      </Message>

      <div class="area" :class="{ conPanel: modo!=='normal' || (panelVisible && (editable || elegido)) }">
        <div class="lienzo">
          <PlanoSvg navegable :compacta="esCelular"
            :tamano="tamano" :ancla="ancla" @iniciar-tamano="iniciarTamano" @cambiar-tamano="cambiarTamano" @terminar-tamano="terminarTamano"
            :ocupacion="coloresOcupacion" :conjunto="conjunto" :movimiento="movimiento" :nivel-visible="nivelActivo" :mostrar-medidas="mostrarMedidas"
            v-show="vista === '2d'" ref="plano" :documento="doc" :croquis="croquis" :seleccion="seleccion" :editable="editable && modo === 'normal'" :marcados="marcados"
            :modo="modo" :puntos="modo==='escala'?puntos:regla" :herramienta="herramienta" :fijos="fijos" @contexto="contextual" @rectangulo="seleccionarVarios" @medida="medir" :vertice-elegido="verticeElegido" :previa="pegando && pegado.puntos.length > 1 ? pegado.puntos : null"
            @seleccionar="elegirPieza" @arrastre-inicio="arrastreInicio" @arrastre="arrastre" @arrastre-fin="arrastreFin" @punto="marcarPunto"
            @elegir-vertice="verticeElegido = $event" @vertice-inicio="verticeInicio" @vertice="moverVertice" @vertice-fin="verticeFin" @agregar-vertice="agregarVertice"
          />
          <Vista3D v-model:camara-movil="camaraMovil" v-model:ficha-abierta="inferiorAbierto" :compacta="esCelular" :busqueda-movil="destinoBuscador" :opciones-movil="destinoCamaras" :conjunto="conjunto" :fijos="fijos" @contexto="contextual" :ocupacion="coloresOcupacion" :movimiento="movimiento" :editable="editable && modo === 'normal'" @arrastre-inicio="arrastreInicio" @arrastre="arrastre" @arrastre-fin="arrastreFin" v-if="vista === '3d'" :documento="doc" :seleccion="seleccion" @seleccionar="elegirPieza">
            <template #sin-webgl>
              <div class="sin-webgl">
                <Message severity="warn" :closable="false">Este equipo no puede mostrar la vista 3D (no tiene WebGL). Te muestro el plano en 2D.</Message>
                <PlanoSvg navegable :compacta="esCelular" :ocupacion="coloresOcupacion" :documento="doc" :mostrar-medidas="mostrarMedidas" :croquis="croquis" :seleccion="seleccion" @seleccionar="elegirPieza" />
              </div>
            </template>
          </Vista3D>
        </div>

        <aside v-if="editable || elegido" v-show="esCelular ? vista==='2d' : modo!=='normal' || panelVisible" class="panel" :class="{plegado:esCelular&&!inferiorAbierto}" aria-label="Datos de lo elegido">
          <button v-if="esCelular && elegido" class="tirador" :aria-expanded="inferiorAbierto" @click="inferiorAbierto=!inferiorAbierto">
            {{elegido.tipo==='estanteria'?ficha(elegido.pieza).nombre+' · '+codigoEstanteria(elegido.pieza):elegido.pieza.nombre}}
            <i :class="inferiorAbierto?'pi pi-angle-down':'pi pi-angle-up'"/>
          </button>
          <!-- Contorno -->
          <template v-if="modo === 'contorno' && doc.plano.contorno">
            <h2>Contorno</h2>
            <p class="nota">{{ doc.plano.contorno.length }} puntos, {{ fmt(doc.plano.ancho) }} × {{ fmt(doc.plano.largo) }} m, {{ fmt(Math.round((Math.abs(area(doc.plano.contorno)) - (doc.plano.exclusiones ?? []).reduce((n,h) => n + Math.abs(area(h)),0)) * 10) / 10) }} m². La pared de cada fila va hasta el punto siguiente.</p>
            <Message v-if="errorDelContorno" severity="error" :closable="false">{{ errorDelContorno }}</Message>
            <table class="tabla-contorno">
              <thead><tr><th>#</th><th>X (m)</th><th>Y (m)</th><th>Pared</th><th><span class="oculto-visual">Quitar</span></th></tr></thead>
              <tbody>
                <tr v-for="(p, i) in doc.plano.contorno" :key="i" :class="{ elegido: i === verticeElegido }" @click="verticeElegido = i">
                  <td>{{ i + 1 }}</td>
                  <td><InputText :id="`v-x-${i}`" :aria-label="`X del punto ${i + 1}`" inputmode="decimal" :model-value="fmt(p.x)" @change="coordenada(i, 'x', ($event.target as HTMLInputElement).value)" /></td>
                  <td><InputText :id="`v-y-${i}`" :aria-label="`Y del punto ${i + 1}`" inputmode="decimal" :model-value="fmt(p.y)" @change="coordenada(i, 'y', ($event.target as HTMLInputElement).value)" /></td>
                  <td class="pared">{{ fmt(Math.round(paredes[i]! * 100) / 100) }} m</td>
                  <td><Button icon="pi pi-times" size="small" severity="danger" text :aria-label="`Quitar el punto ${i + 1}`" :disabled="doc.plano.contorno.length <= MINIMO_PUNTOS" @click.stop="quitarVertice(i)" /></td>
                </tr>
              </tbody>
            </table>
            <div class="botones">
              <Button label="Pegar puntos" icon="pi pi-clipboard" size="small" severity="secondary" @click="abrirPegar" />
              <Button label="Volver al rectángulo" size="small" severity="danger" text @click="volverAlRectangulo" />
            </div>
          </template>

          <!-- Estantería -->
          <template v-else-if="elegido?.tipo === 'estanteria'">
            <h2>{{ ficha(elegido.pieza).nombre }} · {{ codigoEstanteria(elegido.pieza) }}</h2>
            <Button v-if="editable && bloqueos.some(a => a.tipo === 'fuera' && a.ids.includes(seleccion ?? ''))" label="Corregir mueble fuera del plano" @click="recuperacion = copia(elegido.pieza)" />
            <p v-if="almacena(elegido.pieza)" class="nota">{{ ubicacionesDe(elegido.pieza) }} ubicaciones: {{ accesoDe(elegido.pieza) ? 'códigos por cara en Acceso al mobiliario' : elegido.pieza.distribucion?.tramos ? 'códigos por tramo' : elegido.pieza.distribucion?.nichos ? 'códigos en la vista frontal' : rangoCodigos(elegido.pieza) }}. El nivel 1 es el de abajo; la línea gruesa marca el frente.</p>
            <p v-else class="nota">Superficie de trabajo sin ubicaciones de almacenamiento.</p>
            <fieldset :disabled="!editable || fijo" class="grilla-campos">
              <details open class="ancho seccion"><summary>General</summary><div class="grilla-campos">
              <div class="campo"><label for="e-pasillo">Pasillo</label><InputText id="e-pasillo" inputmode="numeric" :model-value="String(elegido.pieza.pasillo)" @change="campo(elegido.pieza, 'pasillo', ($event.target as HTMLInputElement).value, { entero: true, minimo: 1 })" /></div>
              <div class="campo"><label for="e-numero">Número</label><InputText id="e-numero" inputmode="numeric" :model-value="String(elegido.pieza.numero)" @change="campo(elegido.pieza, 'numero', ($event.target as HTMLInputElement).value, { entero: true, minimo: 1 })" /></div>
              </div></details>
              <details open class="ancho seccion"><summary>Estructura</summary><div class="grilla-campos">
              <h3 class="ancho titulo-rack">Dimensiones físicas del mueble</h3>
              <small class="ancho">Solo cambian al editarlas manualmente. La distribución interna no modifica el exterior.</small>
              <DimensionesFisicas :key="revision" :ancla="tamano?.fija ?? ancla" :modificando="!!tamano" :limite="tamano?.limite" @fijar="ancla = $event" :pieza="elegido.pieza" @editar="(clave, input) => rackActual && cambiarMedida(rackActual, clave, input)" />
              <TramosRack v-if="tipoDe(elegido.pieza)==='Rack'" :key="elegido.pieza.id+revision" :pieza="elegido.pieza" :indice="indiceActivo" :nivel="nivelActivo" @seleccionar="elegirTramo" @cambiar="cambiarTramos" />
              <AccesoMueble :indice="indiceActivo" v-if="tipoDe(elegido.pieza) === 'Rack'" :pieza="elegido.pieza" :nivel="nivelActivo" :posicion="posicionActiva"
                @seleccionar="(nivel, posicion) => { nivelRack = nivel; espacioRack = posicion }"
                @cambiar="configurarMueble({ tipo: 'Rack', acceso: $event })" />
              </div></details>
              <details class="ancho estacion seccion">
                <summary>Avanzado · Estación de trabajo · {{ estacion.length }} {{ estacion.length===1?'mueble':'muebles' }}</summary>
                <template v-if="estacion.length>1">
                  <p>{{ estacion.map(codigoEstanteria).join(' · ') }}</p>
                  <label><input type="checkbox" v-model="individual" id="individual"> Mover solo este mueble</label>
                  <p>El giro y las medidas se editan por mueble. Arrastrá o usá las flechas para trasladar.</p>
                  <Button label="Desagrupar" size="small" severity="secondary" @click="cambiar(()=>agrupar(estacion,null))"/>
                </template>
                <select id="socio" aria-label="Mueble para agrupar" v-model="socio">
                  <option value="">Elegí otro mueble</option>
                  <option v-for="p in doc.estanterias.filter(p=>!estacion.includes(p))" :key="p.id" :value="p.id">
                    {{ codigoEstanteria(p) }} · {{ ficha(p).nombre }}{{p.mueble?.estacion?' (sumar estación)':''}}
                  </option>
                </select>
                <Button label="Agrupar" size="small" :disabled="!socio" @click="unir"/>
              </details>
              <OpcionesMueble :key="revision" :opciones="elegido.pieza.mueble" @cambiar="configurarMueble" />
              <EquipoMesa v-if="elegido.pieza.mueble?.tipo==='Mesa'" :key="elegido.pieza.id+revision" :pieza="elegido.pieza" @cambiar="configurarMueble"/>
              <template v-if="almacena(elegido.pieza)">
                <details open class="ancho seccion"><summary>Configuración interna</summary><div class="grilla-campos">
                <template v-if="!elegido.pieza.distribucion?.nichos">
                <Button v-if="tipoDe(elegido.pieza)==='Modular'" class="ancho" label="Personalizar nichos" severity="secondary"
                  @click="cambiarNichos(desdeUniforme(elegido.pieza))" />
                <template v-if="!elegido.pieza.distribucion?.tramos">
                <div class="campo"><label for="e-niveles">{{ ficha(elegido.pieza).filas }}</label><InputText id="e-niveles" inputmode="numeric" :model-value="textoCm(elegido.pieza.niveles)" @change="cambiarMedida(elegido.pieza, 'niveles', $event.target as HTMLInputElement)" /></div>
                <div class="campo"><label for="e-posiciones">{{ ficha(elegido.pieza).columnas }}</label><InputText id="e-posiciones" inputmode="numeric" :model-value="textoCm(elegido.pieza.posicionesPorNivel)" @change="cambiarMedida(elegido.pieza, 'posicionesPorNivel', $event.target as HTMLInputElement)" /></div>
                </template>
                <small v-if="elegido.pieza.distribucion?.tramos" class="ancho">Valores heredados por todos los tramos</small>
                <div class="campo ancho"><label for="e-modulo">Largo por espacio (m)</label>
                  <InputText id="e-modulo" inputmode="decimal" :model-value="elegido.pieza.distribucion?.largoEspacioM == null ? '' : textoCm(elegido.pieza.distribucion.largoEspacioM)"
                    placeholder="Automático" @change="ajustarInterior(elegido.pieza, 'largoEspacioM', $event.target as HTMLInputElement)" />
                </div>
                <div v-for="u in utiles" :key="elegido.pieza.id + u.clave" class="campo">
                  <label :for="u.id">{{ u.etiqueta }}</label>
                  <InputText :id="u.id" inputmode="decimal" :model-value="valorUtil(elegido.pieza, u.clave)"
                    :placeholder="u.clave === 'anchoUtilCm' ? fmt(elegido.pieza.ancho * 100) : fmt(elegido.pieza.alto * 100 / elegido.pieza.niveles)"
                    :invalid="invalida(elegido.pieza, u.clave)"
                    @update:model-value="editarUtil(elegido.pieza, u.clave, $event ?? '')"
                    @blur="confirmarUtil(elegido.pieza, u.clave)"
                    @keydown.enter.prevent="($event.target as HTMLInputElement).blur()"
                    @keydown.esc.prevent="delete borradores[claveUtil(elegido.pieza, u.clave)]" />
                </div>
                <small class="ancho">El ancho útil corresponde al nivel completo. La altura útil se aplica a cada nivel sin personalizar.</small>
                </template>
                <MedidasIndividuales :clave="nichoActivo" @elegir="nichoActivo=$event" @nichos="cambiarNichos" :indice="indiceActivo" @tramo="elegirTramo" :pieza="elegido.pieza" :campos="utiles" :editable="editable"
                  :nivel="nivelActivo" :posicion="posicionActiva"
                  @seleccionar="(nivel, posicion) => { nivelRack = nivel; espacioRack = posicion }"
                  @editar="(clave, input) => rackActual && ajustarInterior(rackActual, clave, input)" />
                </div></details>
                <Contenedores :key="elegido.pieza.id" :documento="doc" :pieza="elegido.pieza" :editable="editable"
                  :nivel="nichoSeleccionado?.nivel ?? nivelActivo" :posicion="nichoSeleccionado?.posicion ?? (indiceActivo*100+(posicionActiva || 1))"
                  @cambiar="lista=>cambiar(d=>{d.contenedores=lista})" />
              </template>
              <details open class="ancho seccion"><summary>Ubicaciones</summary><div class="grilla-campos">
              <div class="campo"><label for="e-giro">Giro (°)</label><InputText id="e-giro" :key="'giro' + revision" inputmode="decimal" :model-value="fmt(elegido.pieza.rotacion)" @change="posicion(elegido.pieza, 'rotacion', $event.target as HTMLInputElement)" /></div>
              <div class="campo"><label for="e-x">X (m)</label><InputText id="e-x" :key="'x' + revision" inputmode="decimal" :model-value="fmt(elegido.pieza.x)" @change="posicion(elegido.pieza, 'x', $event.target as HTMLInputElement)" /></div>
              <div class="campo"><label for="e-y">Y (m)</label><InputText id="e-y" :key="'y' + revision" inputmode="decimal" :model-value="fmt(elegido.pieza.y)" @change="posicion(elegido.pieza, 'y', $event.target as HTMLInputElement)" /></div>
              <div class="campo ancho"><label for="e-sector">Sector</label>
                <select id="e-sector" class="lista" :value="elegido.pieza.sectorId ?? ''" @change="sectorDe(elegido.pieza, ($event.target as HTMLSelectElement).value)">
                  <option value="">Sin sector</option>
                  <option v-for="s in doc.sectores" :key="s.id" :value="s.id">{{ s.nombre }}</option>
                </select>
              </div>
              </div></details>
            </fieldset>
            <details v-if="calculo" class="seccion"><summary>Capacidad</summary><section class="capacidad">
              <div class="grilla-campos">
                <small v-if="nivelActual && !rackActual?.distribucion?.nichos" class="ancho">Nivel {{ nivelActivo }} · Espacio {{ posicionActiva || 1 }} · {{ fmt(nivelActual.espacios[(posicionActiva || 1) - 1]!.anchoCm) }} cm de ancho</small>
                <div class="campo ancho"><label for="prod-alto">Altura caja (cm)</label><InputText id="prod-alto" v-model="producto.altura" inputmode="decimal" placeholder="Opcional" /></div>
                <div class="campo"><label for="prod-ancho">Ancho caja (cm)</label><InputText id="prod-ancho" v-model="producto.ancho" inputmode="decimal" placeholder="Ej. 30" /></div>
                <div class="campo"><label for="prod-fondo">Fondo caja (cm)</label><InputText id="prod-fondo" v-model="producto.fondo" inputmode="decimal" placeholder="Opcional" /></div>
              </div>
              <div aria-live="polite">
                <label class="campo">Máx. capas<input id="prod-capas" type="number" min="1" step="1" v-model="producto.capas"></label>
                <label><input type="checkbox" id="prod-giro" v-model="producto.giro"> Permitir giro de 90° en la base</label>
                <p v-if="calculo.error" class="nota">{{ calculo.error }}</p>
                <template v-else-if="calculo.resultado">
                  <strong>{{ calculo.resultado.total }} unidades en el mueble</strong>
                  <p v-if="calculo.contenedores" class="nota">En los nichos ocupados solo se suma la capacidad de sus contenedores.</p>
                  <p v-else-if="rackActual?.distribucion?.nichos" class="nota">{{ calculo.resultado.posicion }} en este nicho</p>
                  <p v-else class="nota">{{ calculo.resultado.posicion }} en este espacio · {{ calculo.resultado.nivel }} en este nivel</p>
                  <small v-for="r in calculo.porCara" :key="r.cara">{{ r.cara === 'AB' ? 'Espacio compartido' : 'Cara ' + r.cara }} · {{ r.cantidad }} unidades estimadas</small>
                  <small v-if="!calculo.porCara && !calculo.restringida">{{ calculo.resultado.porFila }} de frente × {{ calculo.resultado.filas }} en profundidad por espacio</small>
                </template>
              </div>
              <small>Sin fondo se calcula una fila. Sin altura no se verifica el alto de la caja. Una capa por defecto. El giro intercambia ancho y fondo. No se comprueba la carga por peso ni se descuenta el stock.</small>
            </section></details>
          </template>

          <!-- Sector -->
          <template v-else-if="elegido?.tipo === 'sector'">
            <h2>Sector {{ elegido.pieza.nombre }}</h2>
            <fieldset :disabled="!editable" class="grilla-campos">
              <div class="campo ancho"><label for="s-nombre">Nombre</label><InputText id="s-nombre" maxlength="50" :model-value="elegido.pieza.nombre" @change="texto(elegido.pieza, 'nombre', ($event.target as HTMLInputElement).value.trim() || elegido.pieza.nombre)" /></div>
              <div class="campo ancho"><label for="s-codigo">Código para guardar en el sector</label><InputText id="s-codigo" maxlength="20" autocapitalize="characters" placeholder="Se genera al guardar" :model-value="elegido.pieza.codigo ?? ''" @change="codigoSector(elegido.pieza, ($event.target as HTMLInputElement).value)" /></div>
              <div class="campo"><label for="s-color">Color</label><input id="s-color" type="color" class="color" :value="elegido.pieza.color" @change="texto(elegido.pieza, 'color', ($event.target as HTMLInputElement).value)" /></div>
              <div class="campo"><label for="s-giro">Giro (°)</label><InputText id="s-giro" inputmode="decimal" :model-value="fmt(elegido.pieza.rotacion)" @change="campo(elegido.pieza, 'rotacion', ($event.target as HTMLInputElement).value)" /></div>
              <div class="campo"><label for="s-ancho">Ancho (m)</label><InputText id="s-ancho" inputmode="decimal" :model-value="fmt(elegido.pieza.ancho)" @change="campo(elegido.pieza, 'ancho', ($event.target as HTMLInputElement).value, { grilla: true, minimo: 0.1 })" /></div>
              <div class="campo"><label for="s-largo">Largo (m)</label><InputText id="s-largo" inputmode="decimal" :model-value="fmt(elegido.pieza.largo)" @change="campo(elegido.pieza, 'largo', ($event.target as HTMLInputElement).value, { grilla: true, minimo: 0.1 })" /></div>
              <div class="campo"><label for="s-x">X (m)</label><InputText id="s-x" inputmode="decimal" :model-value="fmt(elegido.pieza.x)" @change="campo(elegido.pieza, 'x', ($event.target as HTMLInputElement).value, { grilla: true })" /></div>
              <div class="campo"><label for="s-y">Y (m)</label><InputText id="s-y" inputmode="decimal" :model-value="fmt(elegido.pieza.y)" @change="campo(elegido.pieza, 'y', ($event.target as HTMLInputElement).value, { grilla: true })" /></div>
            </fieldset>
          </template>

          <!-- Zona -->
          <template v-else-if="elegido?.tipo === 'zona'">
            <h2>Zona {{ elegido.pieza.nombre }}</h2>
            <p class="nota">Su código se escanea como el de cualquier ubicación.</p>
            <fieldset :disabled="!editable" class="grilla-campos">
              <div class="campo ancho"><label for="z-nombre">Nombre</label><InputText id="z-nombre" maxlength="50" :model-value="elegido.pieza.nombre" @change="texto(elegido.pieza, 'nombre', ($event.target as HTMLInputElement).value.trim() || elegido.pieza.nombre)" /></div>
              <div class="campo ancho"><label for="z-codigo">Código</label><InputText id="z-codigo" maxlength="20" autocapitalize="characters" :model-value="elegido.pieza.codigo" @change="codigoZona(elegido.pieza, ($event.target as HTMLInputElement).value)" /></div>
              <div class="campo"><label for="z-ancho">Ancho (m)</label><InputText id="z-ancho" inputmode="decimal" :model-value="fmt(elegido.pieza.ancho)" @change="campo(elegido.pieza, 'ancho', ($event.target as HTMLInputElement).value, { grilla: true, minimo: 0.1 })" /></div>
              <div class="campo"><label for="z-largo">Largo (m)</label><InputText id="z-largo" inputmode="decimal" :model-value="fmt(elegido.pieza.largo)" @change="campo(elegido.pieza, 'largo', ($event.target as HTMLInputElement).value, { grilla: true, minimo: 0.1 })" /></div>
              <div class="campo"><label for="z-x">X (m)</label><InputText id="z-x" inputmode="decimal" :model-value="fmt(elegido.pieza.x)" @change="campo(elegido.pieza, 'x', ($event.target as HTMLInputElement).value, { grilla: true })" /></div>
              <div class="campo"><label for="z-y">Y (m)</label><InputText id="z-y" inputmode="decimal" :model-value="fmt(elegido.pieza.y)" @change="campo(elegido.pieza, 'y', ($event.target as HTMLInputElement).value, { grilla: true })" /></div>
              <div class="campo"><label for="z-giro">Giro (°)</label><InputText id="z-giro" inputmode="decimal" :model-value="fmt(elegido.pieza.rotacion)" @change="campo(elegido.pieza, 'rotacion', ($event.target as HTMLInputElement).value)" /></div>
            </fieldset>
          </template>

          <!-- Nada elegido: el plano y el croquis -->
          <template v-else-if="editable">
            <h2>Plano</h2>
            <fieldset class="grilla-campos">
              <div class="campo ancho"><label for="p-nombre">Nombre</label><InputText id="p-nombre" maxlength="100" :model-value="doc.plano.nombre" @change="texto(doc.plano, 'nombre', ($event.target as HTMLInputElement).value.trim() || doc.plano.nombre)" /></div>
              <div class="campo"><label for="p-ancho">Ancho (m)</label><InputText id="p-ancho" :key="'ancho' + revision" inputmode="decimal" :disabled="!!doc.plano.contorno" :model-value="fmt(doc.plano.ancho)" @change="campo(doc.plano, 'ancho', ($event.target as HTMLInputElement).value, { grilla: true, minimo: 0.1 })" /></div>
              <div class="campo"><label for="p-largo">Largo (m)</label><InputText id="p-largo" :key="'largo' + revision" inputmode="decimal" :disabled="!!doc.plano.contorno" :model-value="fmt(doc.plano.largo)" @change="campo(doc.plano, 'largo', ($event.target as HTMLInputElement).value, { grilla: true, minimo: 0.1 })" /></div>
              <div class="campo"><label for="p-alto">Alto (m)</label><InputText id="p-alto" inputmode="decimal" :model-value="fmt(doc.plano.alto)" @change="campo(doc.plano, 'alto', ($event.target as HTMLInputElement).value, { grilla: true, minimo: 0.1 })" /></div>
            </fieldset>
            <h2>Contorno</h2>
            <p class="nota chico">
              <template v-if="doc.plano.contorno">{{ doc.plano.contorno.length }} puntos. El ancho y el largo salen del contorno.</template>
              <template v-else>Es un rectángulo. Si el depósito tiene entrantes (un patio, una escalera), dibujá su forma real.</template>
            </p>
            <div class="botones">
              <Button :label="doc.plano.contorno ? 'Editar contorno' : 'Dibujar contorno'" icon="pi pi-pencil" size="small" severity="secondary" @click="empezarContorno" />
              <Button label="Pegar puntos" icon="pi pi-clipboard" size="small" severity="secondary" text @click="abrirPegar" />
            </div>
            <h2>Croquis</h2>
            <p v-if="version === 0" class="nota">Guardá el plano una vez para poder subir el croquis.</p>
            <template v-else>
              <input ref="archivo" type="file" accept="image/png,image/jpeg,image/webp" hidden @change="subirCroquis" />
              <div class="botones">
                <Button :label="croquis ? 'Cambiar imagen' : 'Subir imagen'" icon="pi pi-image" size="small" severity="secondary" :loading="subiendo" @click="archivo?.click()" />
                <Button v-if="croquis" label="Quitar" size="small" severity="danger" text @click="quitarCroquis" />
              </div>
              <p class="nota chico">PNG, JPG o WebP de hasta 10 MB. Para planos vectoriales con contornos de cualquier color, usá Importar PDF.</p>
              <template v-if="croquis">
                <div class="botones">
                  <Button label="Fijar escala" icon="pi pi-arrows-h" size="small" :disabled="modo === 'escala'" @click="empezarEscala" />
                  <Button v-if="!doc.plano.contorno" label="Medidas del croquis" size="small" severity="secondary" text title="El plano toma el tamaño de la imagen con la escala fijada" @click="usarMedidasCroquis" />
                </div>
                <fieldset class="grilla-campos">
                  <div class="campo ancho"><label for="c-opacidad">Transparencia</label><input id="c-opacidad" type="range" min="0.1" max="1" step="0.05" :value="doc.plano.croquisOpacidad" @change="campo(doc.plano, 'croquisOpacidad', ($event.target as HTMLInputElement).value)" /></div>
                  <div class="campo"><label for="c-x">Corrido X (m)</label><InputText id="c-x" inputmode="decimal" :model-value="fmt(doc.plano.croquisX)" @change="campo(doc.plano, 'croquisX', ($event.target as HTMLInputElement).value, { grilla: true })" /></div>
                  <div class="campo"><label for="c-y">Corrido Y (m)</label><InputText id="c-y" inputmode="decimal" :model-value="fmt(doc.plano.croquisY)" @change="campo(doc.plano, 'croquisY', ($event.target as HTMLInputElement).value, { grilla: true })" /></div>
                  <p class="nota chico ancho">Escala: 1 píxel = {{ fmt(doc.plano.croquisEscala * 100) }} cm. La imagen mide {{ fmt(croquis.anchoPx * doc.plano.croquisEscala) }} × {{ fmt(croquis.altoPx * doc.plano.croquisEscala) }} m.</p>
                </fieldset>
              </template>
            </template>
            <p class="nota chico">Tocá una pieza para ver sus medidas. Arrastrala para moverla (de a 10 cm); con las flechas también. R la gira.</p>
          </template>

          <section v-if="editable && listaAvisos.length" class="avisos" aria-live="polite">
            <h2>Para revisar</h2>
            <ul>
              <li v-for="(a, i) in listaAvisos" :key="i" :class="a.tipo">
                <button type="button" class="aviso" @click="verIncidencia({id:a.ids[0]??''})">{{ a.texto }}</button>
              </li>
            </ul>
            <p v-if="bloqueos.length" class="nota chico">Para guardar, corregí los códigos repetidos, el contorno, las nuevas superposiciones o los muebles fuera de los límites.</p>
          </section>
        </aside>
      </div>
    </template>

    <Dialog v-model:visible="filaAbierta" modal header="Muebles en fila" :style="{ width: '26rem', maxWidth: '94vw' }">
      <form id="form-fila" class="formulario" @submit.prevent="crearFila">
        <p class="nota">
          Copia {{ elegido?.tipo === 'estanteria' ? codigoEstanteria(elegido.pieza) : 'la estantería elegida' }} a lo largo de su frente, con números seguidos.
        </p>
        <div class="campo"><label for="f-cantidad">Cuántas en total (contando ésta)</label><InputText id="f-cantidad" v-model="datosFila.cantidad" inputmode="numeric" /></div>
        <div class="campo"><label for="f-sep">Separación entre una y otra (m)</label><InputText id="f-sep" v-model="datosFila.separacion" inputmode="decimal" /><small>0 = pegadas.</small></div>
      </form>
      <template #footer>
        <Button label="Cancelar" severity="secondary" text @click="filaAbierta = false" />
        <Button type="submit" form="form-fila" label="Agregar" />
      </template>
    </Dialog>

    <Dialog v-model:visible="pidiendoDistancia" modal header="Medida real" :style="{ width: '24rem', maxWidth: '94vw' }" @hide="puntos.length === 2 && modo === 'escala' && cancelarEscala()">
      <form id="form-escala" class="formulario" @submit.prevent="aplicarEscala">
        <div class="campo">
          <label for="d-real">¿Cuántos metros hay entre los dos puntos?</label>
          <InputText id="d-real" v-model="distancia" inputmode="decimal" placeholder="Por ejemplo 12,5" autofocus />
        </div>
      </form>
      <template #footer>
        <Button label="Cancelar" severity="secondary" text @click="cancelarEscala" />
        <Button type="submit" form="form-escala" label="Fijar escala" />
      </template>
    </Dialog>

    <Dialog v-model:visible="revisando" modal header="Validación del depósito" :style="{width:'36rem',maxWidth:'96vw'}">
      <strong>{{ criticos }} errores críticos · {{ informe.length-criticos }} advertencias</strong>
      <p v-if="!informe.length">Sin incidencias detectadas.</p>
      <div v-for="(item,i) in informe" :key="i" style="padding:.5rem 0;border-bottom:1px solid var(--p-content-border-color)">
        <b :style="{color:item.aviso?'#955407':'#b42318'}">{{ item.aviso?'Aviso':'Error' }}</b> · {{ item.texto }}
        <div>
          <template v-for="(o,j) in item.objetivos" :key="j">
            <Button v-if="elementos.has(o.id)" text size="small" icon="pi pi-map-marker"
              :label="[elementos.get(o.id)?.nombre,o.etiqueta].filter(Boolean).join(' · ')+' ('+(j+1)+')'" @click="verIncidencia(o)" />
            <small v-else>Sin posición en el plano</small>
          </template>
          <Button v-if="!item.objetivos.length" text size="small" label="Ver plano" @click="verIncidencia({id:''})" />
        </div>
      </div>
    </Dialog>
    <Dialog v-if="dxf" visible modal header="Importar contorno del DXF" :style="{ width: '38rem', maxWidth: '96vw' }" @update:visible="dxf = undefined">
      <fieldset style="max-height:8rem;overflow:auto">
        <legend>Capas</legend>
        <label v-for="c in dxf.capas" :key="c" style="margin-right:1rem"><input v-model="capasDxf" type="checkbox" :value="c"> {{ c }}</label>
      </fieldset>
      <p>Unidad detectada · {{ dxf.unidad?.[0] ?? 'Desconocida' }}</p>
      <label>Metros por unidad <input v-model="escalaDxf" inputmode="decimal" placeholder="Ej. 0,001 para mm"></label>
      <p v-if="dibujo.abiertos">Se omitieron trazos abiertos o ramificados.</p>
      <p v-if="dibujo.degenerados">Se omitieron contornos sin área válida.</p>
      <p v-if="dibujo.omitidos.length">Geometrías incompatibles u omitidas · {{ dibujo.omitidos.join(', ') }}</p>
      <template v-if="previoDxf">
        <p>Elegí un perímetro y marcá las exclusiones que quieras agregar.</p>
        <div style="max-height:8rem;overflow:auto">
          <div v-for="(f,i) in dibujo.figuras" :key="i">
            <label><input v-model="exteriorDxf" type="radio" :value="i"> Figura {{ i+1 }} · {{ f.length }} puntos</label>
            <label v-if="i !== exteriorDxf"><input v-model="huecosDxf" type="checkbox" :value="i"> Exclusión {{ i+1 }}</label>
          </div>
        </div>
        <svg v-if="previoDxf.medidas.ancho > 0 && previoDxf.medidas.largo > 0" width="100%" height="200" :viewBox="'0 0 '+previoDxf.medidas.ancho+' '+previoDxf.medidas.largo">
          <polygon v-for="(f,i) in [previoDxf.contorno,...previoDxf.todas]" :key="i" :points="f.map(p => p.x+','+p.y).join(' ')" :fill="i ? '#fbd4b6' : '#d6eee6'" stroke="#165542" stroke-width="2" vector-effect="non-scaling-stroke"/>
        </svg>
        <p v-if="previoDxf.error" role="alert">{{ previoDxf.error }}</p>
        <p v-else>{{ previoDxf.medidas.ancho }} × {{ previoDxf.medidas.largo }} m · Se reemplazará el perímetro. Se conservan muebles y exclusiones existentes.</p>
      </template>
      <p v-else>No hay contornos cerrados en las capas seleccionadas.</p>
      <template #footer>
        <Button label="Cancelar" text @click="dxf = undefined" />
        <Button label="Aplicar DXF" :disabled="!previoDxf || !!previoDxf.error" @click="aplicarDxf" />
      </template>
    </Dialog>
    <ImportarRaster v-if="imagenPlano" :key="paginaActual" :imagen="imagenPlano" :planta="nombrePlanta" :existentes="doc?.plano.exclusiones??[]" :paginas="paginasRaster" :pagina="paginaActual" @pagina="verPagina" @cerrar="imagenPlano=undefined" @aplicar="aplicarImagen"/>
    <Dialog v-model:visible="mostrandoPdf" modal header="Importar contorno del PDF" :style="{ width: '38rem', maxWidth: '96vw' }">
      <Button v-if="paginasRaster.length" label="Usar imagen escaneada" @click="verPagina(paginasRaster[0]!)"/>
      <div class="opciones-pdf">
        <button v-for="(f,i) in figuras" :key="i" type="button" :aria-pressed="i === indiceFigura" @click="elegirFigura(i)">
          <svg :viewBox="'-5 -5 ' + (limites(f.puntos).ancho + 10) + ' ' + (limites(f.puntos).largo + 10)">
            <polygon :points="f.puntos.map(p => p.x + ',' + p.y).join(' ')" fill="#d6eee6" stroke="#165542" stroke-width="2" vector-effect="non-scaling-stroke"/>
          </svg>
          Página {{ f.pagina }} · {{ f.superficie ? fmt(f.superficie) + ' m²' : 'Figura ' + (i+1) }}
        </button>
      </div>
      <div class="herramientas">
        <Button label="90° izquierda" icon="pi pi-replay" size="small" severity="secondary" @click="girarPdf(-90)" />
        <Button label="90° derecha" icon="pi pi-refresh" size="small" severity="secondary" @click="girarPdf(90)" />
      </div>
      <div class="campo"><label for="area-pdf">Superficie del contorno (m²)</label><InputText id="area-pdf" v-model="superficiePdf" inputmode="decimal" /></div>
      <p v-if="errorPdf">{{ errorPdf }}</p>
      <p v-else>{{ puntosPdf.length }} vértices · {{ fmt(limites(puntosPdf).ancho) }} × {{ fmt(limites(puntosPdf).largo) }} m</p>
      <p class="nota">Verificá la superficie y las medidas. La escala se estima a partir del área. El PDF queda en tu equipo.</p>
      <p v-if="doc">Se reemplazará el contorno. Las estanterías y zonas conservarán sus posiciones.</p>
      <p v-else>El nuevo plano usará el nombre y la altura del formulario. Podés editarlos después.</p>
      <template #footer>
        <Button label="Cancelar" text @click="mostrandoPdf = false" />
        <Button label="Aplicar contorno" :disabled="!!errorPdf" @click="aplicarPdf" />
      </template>
    </Dialog>

    <Dialog v-model:visible="pegando" modal header="Pegar los puntos del contorno" :style="{ width: '40rem', maxWidth: '96vw' }">
      <div class="pegar">
        <div class="campo">
          <label for="pegar-texto">Un punto por línea, «x; y», en metros y en orden (siguiendo la pared). Sirve coma o punto decimal.</label>
          <textarea id="pegar-texto" v-model="textoPegado" class="p-inputtext" rows="14" spellcheck="false" placeholder="0; 0&#10;6,90; 0&#10;6,90; 2,00&#10;…" />
        </div>
        <div class="previa" aria-live="polite">
          <svg v-if="cajaPegado" :viewBox="cajaPegado.viewBox" role="img" aria-label="Vista previa del contorno">
            <path :d="cajaPegado.camino" :fill="errorPegado || pegado.errores.length ? '#ffebee' : '#fff'" :stroke="errorPegado ? '#c62828' : '#1d2a26'" :stroke-width="cajaPegado.trazo * 2" stroke-linejoin="round" />
            <g v-for="(p, i) in pegado.puntos" :key="i">
              <circle :cx="p.x" :cy="p.y" :r="cajaPegado.trazo * 3" fill="#b05a17" />
              <text :x="p.x + cajaPegado.trazo * 4" :y="p.y - cajaPegado.trazo * 4" :font-size="cajaPegado.trazo * 9" fill="#1d2a26">{{ i + 1 }}</text>
            </g>
          </svg>
          <p v-if="pegado.errores.length" class="error-pegado">No entiendo {{ pegado.errores.length === 1 ? 'la línea' : 'las líneas' }} {{ pegado.errores.map((e) => e.linea).join(', ') }}: «{{ pegado.errores[0]!.texto }}».</p>
          <p v-else-if="errorPegado" class="error-pegado">{{ errorPegado }}</p>
          <p v-else-if="pegado.puntos.length" class="nota chico">
            {{ pegado.puntos.length }} puntos · {{ fmt(limites(pegado.puntos).ancho) }} × {{ fmt(limites(pegado.puntos).largo) }} m · {{ fmt(Math.round(Math.abs(area(pegado.puntos)) * 10) / 10) }} m². También lo ves en el plano, punteado.
          </p>
        </div>
      </div>
      <template #footer>
        <Button label="Cancelar" severity="secondary" text @click="pegando = false" />
        <Button label="Aplicar" :disabled="!puedeAplicarPegado" @click="aplicarPegado" />
      </template>
    </Dialog>

    <Dialog :visible="reimprimir !== null" modal header="Revisá las ubicaciones afectadas" :closable="false" :style="{ width: '32rem', maxWidth: '94vw' }">
      <p>Se modificarán {{ reimprimir?.length }} ubicaciones. Verificá que estén libres antes de confirmar y reemplazá las etiquetas impresas que correspondan.</p>
      <ul class="reimprimir">
        <li v-for="r in reimprimir" :key="r.anterior"><code>{{ r.anterior }}</code> <span v-if="r.nuevo">pasa a ser <code>{{ r.nuevo }}</code></span><span v-else>quedará inactiva</span></li>
      </ul>
      <template v-if="conStock.length">
        <p>Tienen mercadería; el stock sigue en la misma ubicación, con el código nuevo:</p>
        <ul class="reimprimir">
          <li v-for="(s, i) in conStock" :key="i"><code>{{ s.codigo }}</code> → <code>{{ s.nuevo }}</code>: {{ s.cantidad.toLocaleString('es-AR') }} × {{ verArticulo(s) }}</li>
        </ul>
      </template>
      <template v-if="fijasPerdidas.length">
        <p>Estos artículos se quedan sin ubicación fija:</p>
        <ul class="reimprimir">
          <li v-for="(f, i) in fijasPerdidas" :key="i">{{ verArticulo(f) }} (era <code>{{ f.ubicacion }}</code>)</li>
        </ul>
      </template>
      <template #footer>
        <Button label="No guardar" severity="secondary" text @click="reimprimir = null" />
        <Button label="Guardar igual" severity="warn" :loading="guardando" @click="guardar(true)" />
      </template>
    </Dialog>

    <Dialog :visible="bloqueoStock !== null" modal header="Hay mercadería en ubicaciones que se quitan" :style="{ width: '32rem', maxWidth: '94vw' }" @update:visible="bloqueoStock = null">
      <p>El plano no se guardó: estas ubicaciones quedarían inactivas y tienen stock. Movelo a otra ubicación desde Stock y volvé a guardar.</p>
      <table class="bloqueo">
        <thead><tr><th>Ubicación</th><th>Artículo</th><th>Cantidad</th></tr></thead>
        <tbody><tr v-for="(s, i) in bloqueoStock" :key="i"><td><code>{{ s.codigo }}</code></td><td>{{ verArticulo(s) }}</td><td class="num">{{ s.cantidad.toLocaleString('es-AR') }}</td></tr></tbody>
      </table>
      <template #footer>
        <Button label="Entendido" @click="bloqueoStock = null" />
      </template>
    </Dialog>
  </div>
</template>

<style scoped>
.deposito { display: grid; gap: .75rem; }
.encabezado { margin-bottom: 0; }
.acciones-encabezado { display: flex; gap: .5rem; align-items: center; }
@media (pointer: coarse) {
  /* El selector comparte fila con el título y el resumen mientras haya lugar. */
  :global(.columna:has(> main.mapa > .deposito:not(.movil,.completa) > .area)) {
    display: flex; flex-direction: column;
    height: calc(100dvh - var(--alto-barra) - env(safe-area-inset-top,0px));
  }
  :global(main.ancho.mapa:has(> .deposito:not(.movil,.completa) > .area)) {
    display: flex; flex: 1; min-height: 0; width: 100%;
    padding-top: .5rem;
  }
  .deposito:not(.movil,.completa):has(> .area) {
    display: flex; flex-direction: column; width: 100%;
    gap: .5rem;
    & > :not(.area) { flex-shrink: 0; }
    .area { flex: 1; min-height: 22rem; grid-template-rows: 100%; }
    @media (max-width: 64rem) {
      /* La ficha sigue debajo del lienzo y conserva el alto de sus campos. */
      .area.conPanel { grid-template-rows: 100% max-content; }
    }
    .lienzo { height: 100%; }
    @media (width > 64rem) { .panel { max-height: 100%; } }
    .datos-plano { display: grid; grid-template-columns: minmax(0,1fr) auto; align-items: center; width: 100%; gap: 0 .5rem; }
    .datos-plano h1 { font-size: 1.25rem; margin: 0; }
    .datos-plano .nota { grid-column: 1; margin: 0; font-size: .875rem; }
    .datos-plano .plantas { grid-column: 2; grid-row: 1 / 3; max-width: 60vw; }
    .datos-plano :deep(select) { min-width: 0; max-width: 100%; }
    .encabezado { gap: .5rem; }
    .acciones-encabezado { flex-wrap: wrap; gap: .25rem; }
    .acciones-encabezado :deep(.p-button) { padding-inline: .45rem; }
  }
}
.enlace-boton { display: inline-flex; gap: .45rem; align-items: center; text-decoration: none; }
.nuevo { max-width: 30rem; }
.tres { display: grid; grid-template-columns: repeat(3, 1fr); gap: .75rem; }
.rapida{display:flex;align-items:center;border:1px solid var(--linea);border-radius:6px}
.rapida input,.orden input,.orden select,.lectura{font:inherit;color:inherit;padding:.35rem;background:white;border:1px solid var(--linea);border-radius:5px}
.rapida input{border:0;width:12rem}
.orden input{width:4rem}
.lectura,.seccion>summary{cursor:pointer}
.seccion{min-width:0}
.seccion>summary{font-weight:600;padding:.5rem .3rem;border-top:1px solid var(--linea)}
.seccion>summary:hover,.lectura:hover{background:#ebe8df}
.seleccion{font-size:.85rem;color:#8d4514}
.barra-vista,.orden{font-size:.86rem}
.herramientas.barra-vista { gap: .12rem; padding: .3rem; }
.barra-vista :deep(.p-button:not(.p-button-icon-only)) { padding-inline: .4rem; }
.barra-vista :deep(.p-button-icon-only) { width: 2rem; height: 2rem; }
.barra-vista .rapida input { width: clamp(7rem, 9vw, 9rem); }
.barra-vista .ajuste { display: inline-flex; gap: .2rem; align-items: center; cursor: pointer; padding: .25rem; min-height: 2rem; }
.barra-vista .ajuste input { margin: 0; }
.barra-vista .alternar { gap: .1rem; }
@media (pointer: coarse) {
  .barra-vista :deep(.p-button-icon-only) { width: 2.2rem; height: 2.4rem; }
  .barra-vista .ajuste { min-height: 2.4rem; }
}
.herramientas { display: flex; flex-wrap: wrap; align-items: center; gap: .35rem; padding: .4rem; background: #fff; border: 1px solid var(--linea); border-radius: 8px; }
.separador { width: 1px; align-self: stretch; background: var(--linea); margin: 0 .25rem; }
.empuje { flex: 1; }
.pendiente { color: var(--acento); font-size: .88rem; font-weight: 600; }
.alternar { display: inline-flex; gap: .2rem; }
.sin-webgl { display: grid; grid-template-rows: auto 1fr; height: 100%; gap: .5rem; padding: .5rem; }
.area { display: grid; gap: .75rem; }
.area.conPanel { grid-template-columns: minmax(0, 1fr) 19rem; }
.lienzo { height: calc(100vh - 15rem); min-height: 22rem; border: 1px solid var(--linea); border-radius: 8px; overflow: hidden; }
.titulo-rack { font-size: .95rem; border-top: 1px solid var(--linea); margin: .3rem 0 0; padding-top: .6rem; }
.capacidad { display: grid; gap: .6rem; border-top: 1px solid var(--linea); padding-top: .5rem; }
.capacidad small { color: #52645e; line-height: 1.4; }
.capacidad strong { color: #166452; }
.panel { display: grid; align-content: start; gap: .6rem; max-height: calc(100vh - 15rem); overflow: auto; padding-right: .25rem; }
.panel h2 { font-size: 1.05rem; margin: .25rem 0 0; }
.panel .nota { margin: 0; font-size: .9rem; }
.chico { font-size: .85rem !important; }
.grilla-campos { min-width:0; display: grid; grid-template-columns: minmax(0,1fr) minmax(0,1fr); gap: .6rem; border: 0; padding: 0; margin: 0; }
.grilla-campos .ancho { grid-column: 1 / -1; }
.grilla-campos .p-inputtext, .lista { width: 100%; padding: .45rem .6rem; }
.lista { font: inherit; border: 1px solid #cbd5e1; border-radius: 6px; background: #fff; color: inherit; min-height: 2.4rem; }
:deep(.espejo) { transform: scaleX(-1); }
.grilla-campos label { font-size: .85rem; }
.color { width: 100%; height: 2.4rem; border: 1px solid var(--linea); border-radius: 6px; background: #fff; padding: 2px; }
.botones { display: flex; flex-wrap: wrap; gap: .4rem; }
.avisos ul { list-style: none; padding: 0; margin: 0; display: grid; gap: .25rem; }
.aviso { all: unset; cursor: pointer; display: block; padding: .35rem .5rem; border-radius: 6px; font-size: .88rem; background: #fff3e0; color: #7a4a00; }
.repetido .aviso { background: #ffebee; color: #b71c1c; font-weight: 600; }
.aviso:hover, .aviso:focus-visible { outline: 2px solid var(--acento); }
.opciones-pdf { display: flex; overflow-x: auto; gap: .75rem; padding-bottom: 1rem; }
.opciones-pdf button { background: white; color: #163a30; border: 2px solid #ddd; border-radius: .6rem; padding: .65rem; cursor: pointer; }
.opciones-pdf button[aria-pressed=true] { border-color: #167154; background: #effaf5; }
.opciones-pdf svg { display: block; width: 12rem; height: 13rem; margin-bottom: .5rem; }
.tabla-contorno { width: 100%; border-collapse: collapse; font-size: .88rem; }
.tabla-contorno th { text-align: left; font-weight: 600; font-size: .8rem; color: var(--suave, #5d6964); padding: .15rem .2rem; }
.tabla-contorno td { padding: .1rem .2rem; }
.tabla-contorno .p-inputtext { width: 100%; padding: .3rem .4rem; font-size: .88rem; }
.tabla-contorno tr.elegido td { background: #fdf0e4; }
.tabla-contorno .pared { white-space: nowrap; color: #5d6964; }
.pegar { display: grid; grid-template-columns: 1fr 1fr; gap: 1rem; }
.pegar textarea { width: 100%; font-family: ui-monospace, Consolas, monospace; font-size: .9rem; resize: vertical; }
.previa svg { width: 100%; height: 18rem; background: #ebe8df; border-radius: 6px; }
.error-pegado { color: #b71c1c; font-weight: 600; font-size: .9rem; }
@media (max-width: 40rem) { .pegar { grid-template-columns: 1fr; } .previa svg { height: 12rem; } }
.reimprimir { max-height: 14rem; overflow: auto; padding-left: 1.1rem; }
.reimprimir code { font-weight: 700; }
.bloqueo { width: 100%; border-collapse: collapse; font-size: .93rem; }
.bloqueo th, .bloqueo td { text-align: left; padding: .3rem .4rem; border-bottom: 1px solid var(--linea); vertical-align: top; }
.bloqueo small { display: block; color: var(--suave); }
.bloqueo .num { text-align: right; font-variant-numeric: tabular-nums; }
/* Tablet vertical: el panel va abajo. */
@media (max-width: 64rem) {
  .area.conPanel { grid-template-columns: 1fr; }
  .lienzo { height: 60vh; }
  .panel { max-height: none; }
}
@media (max-width: 40rem) {
  /* El plano suele ser más ancho que alto: sin espacio vacío arriba y abajo. */
  .lienzo { height: 75vw; min-height: 16rem; }
  .tres { grid-template-columns: 1fr; }
}
.estacion summary{cursor:pointer;font-weight:600}
.estacion select{display:block;margin:.65rem 0;width:100%;padding:.5rem;border:1px solid #ccd6df;border-radius:6px}
.estacion p{font-size:.85rem}
.deposito.completa{position:fixed;inset:0;z-index:20;height:100vh;height:100dvh;background:var(--papel);padding:.5rem;overflow:auto}
.completa:not(.movil){display:flex;flex-direction:column}
.completa:not(.movil) .encabezado{display:none}
.completa:not(.movil) .area{flex:1;min-height:20rem}
.completa:not(.movil) .lienzo{height:100%;min-height:0}
.deposito.movil{
  position:relative;display:flex;flex-direction:column;gap:.35rem;
  height:calc(100vh - 52px - env(safe-area-inset-top,0px));
  height:calc(100dvh - 52px - env(safe-area-inset-top,0px));
  padding:.35rem max(.4rem,env(safe-area-inset-right,0px)) max(.4rem,env(safe-area-inset-bottom,0px)) max(.4rem,env(safe-area-inset-left,0px));
}
.deposito.movil.completa{position:fixed;height:100vh;height:100dvh;padding-top:max(.35rem,env(safe-area-inset-top,0px))}
.movil .area,.movil .area.conPanel{position:relative;display:flex;flex-direction:column;flex:1;min-height:0;gap:0}
.deposito.movil.escribiendo{position:fixed;left:0;right:0;bottom:auto;z-index:20;background:var(--papel);padding-top:max(.35rem,env(safe-area-inset-top,0px))}
.movil.escribiendo .panel,.movil.escribiendo .estado-movil,.movil.escribiendo :deep(.ficha.inferior){display:none}
.movil .lienzo{height:auto;flex:1;min-height:0}
.barra-movil{display:flex;align-items:center;gap:.25rem;min-width:0}
.barra-movil .alternar{display:flex;flex:none;gap:.12rem}
.barra-movil :deep(.p-button){height:40px;padding:.45rem}
.barra-movil :deep(.p-button-icon-only){width:36px;flex:none}
.busqueda-movil{flex:1;min-width:0}
.busqueda-movil .rapida{width:100%;height:40px;background:white}
.busqueda-movil input{width:100%;min-width:0;font-size:16px}
.busqueda-movil button,.estado-movil button,.tirador{border:0;color:var(--tinta);background:white;cursor:pointer}
.busqueda-movil button{height:38px;min-width:34px;border-radius:6px}
.estado-movil{display:flex;align-items:center;gap:.35rem;font-size:.72rem;color:var(--suave);line-height:1.2}
.estado-movil i{font-size:.75rem}
.estado-movil button{border-radius:8px;color:var(--acento);padding:.18rem .5rem}
.movil .encabezado{position:absolute;z-index:6;top:3.2rem;right:max(.5rem,env(safe-area-inset-right,0px));width:min(22rem,94%);display:grid;grid-template-columns:minmax(0,1fr);background:white;border:1px solid var(--linea);border-radius:12px;box-shadow:0 10px 24px #182b2426;max-height:calc(100% - 4rem - env(safe-area-inset-bottom,0px));overflow:auto;padding:.8rem;gap:.35rem}
.completa.movil .encabezado{top:calc(3.2rem + env(safe-area-inset-top,0px));max-height:calc(100% - 4rem - env(safe-area-inset-top,0px) - env(safe-area-inset-bottom,0px))}
.movil h1{font-size:1.05rem}
.movil .acciones-encabezado{display:flex;flex-wrap:wrap;gap:.3rem}
.movil .nota{font-size:.82rem;margin:0}
.fondo-opciones{position:absolute;inset:0;z-index:5;background:#20332922;border:0}
.movil .panel{flex:none;min-height:0;background:white;max-height:max(42px,38%);overflow:auto;touch-action:pan-y;padding:0 .65rem .6rem;display:block;box-shadow:0 2px 10px #0002;border-radius:8px;border-left:4px solid #e8873a;overscroll-behavior:contain}
.movil .panel h2,.movil .panel.plegado>:not(.tirador){display:none}
.movil .panel.plegado{padding-bottom:0}
.tirador{touch-action:manipulation;display:flex;justify-content:space-between;align-items:center;text-align:left;font:inherit;font-size:.9rem;font-weight:700;position:sticky;top:0;width:100%;min-height:42px;z-index:1}
.movil :deep(.ocupacion){max-height:34%;overflow:auto;overscroll-behavior:contain}
@media(pointer:coarse){.barra-vista .ayuda-seleccion{display:none}}
</style>
