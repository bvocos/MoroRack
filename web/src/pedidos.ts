/** Pedidos de Tienda Nube: tipos de la API y lo que no depende de la pantalla. */
import type { ArticuloStock, DatosLocal, FichaUbicacion } from './stock'

export type EstadoPedido = 'PorPreparar' | 'Armando' | 'Armado' | 'Controlado' | 'Despachado'
export type EstadoLinea = 'Emparejada' | 'SinEmparejar' | 'Kit' | 'NoSeArma'

export const ESTADOS: { valor: EstadoPedido; texto: string }[] = [
  { valor: 'PorPreparar', texto: 'Por preparar' },
  { valor: 'Armando', texto: 'Armando' },
  { valor: 'Armado', texto: 'Armado' },
  { valor: 'Controlado', texto: 'Controlado' },
  { valor: 'Despachado', texto: 'Despachado' },
]

/**
 * Cómo se nombra una línea del pedido: el nombre de Tienda Nube y la variante, salvo que el nombre ya la diga
 * («Zapatilla (41,5, Blanco)»). El SKU no se muestra.
 */
export function nombreLinea(l: { nombre: string; variante?: string | null }): string {
  if (!l.variante) return l.nombre
  const valores = l.variante.split('/').map((v) => v.trim()).filter(Boolean)
  return valores.every((v) => l.nombre.includes(v)) ? l.nombre : `${l.nombre} (${l.variante})`
}

export const textoEstado = (e: EstadoPedido) => ESTADOS.find(x => x.valor === e)?.texto ?? e

export interface ZonaDespacho {id:string;codigo:string;nombre:string}
interface Salida {transportista:string;seguimiento:string|null;responsable:string;fecha:string;zona:ZonaDespacho|null}
export interface Despacho {
  version:number; zona:ZonaDespacho|null; incidenciaSalida:string|null
  pendientes:string[]; salidas:Record<string,Salida>; parcial:boolean
  historialSalida:{accion:string; responsable:string;fecha:string;motivo:string|null;zona:ZonaDespacho|null;bultos:string[];salida:Salida|null}[]
}
export interface FilaPedido {
  despacho?:Despacho|null
  id: string
  numero: number
  comprador: string | null
  pagadoEn: string | null
  creadoEnTienda: string
  retiro: boolean
  /** El nombre de la forma de entrega en Tienda Nube («Empire Padel», «Punto de retiro»). */
  formaEntrega?: string | null
  estado: EstadoPedido
  cancelado: boolean
  /** «Falta registrar de dónde salió»: Tienda Nube lo despachó y alguno de sus productos tiene stock ubicado. */
  salioSinRegistrar: boolean
  armandoPor: string | null
  /** El envío en Tienda Nube (unpacked, unshipped, shipped, delivered, partially_*), y desde cuándo. */
  envioTienda?: string | null
  envioTiendaDesde?: string | null
  /** Desde cuándo está en su estado de MoroRack. */
  estadoDesde?: string
  hayQueDevolver: boolean
  /** No hay nada que sacar del estante y nunca se sacó nada (por ejemplo, sólo el envío): lo cierra una persona. */
  nadaParaPreparar?: boolean
  productos: number
  porResolver: number
}

/** Cómo está la lectura de Tienda Nube: para decir por qué no hay pedidos. El error lo ve sólo el administrador. */
export interface LecturaTienda {
  estado: 'sinConectar' | 'sinActivar' | 'sinRevisar' | 'conError' | 'alDia'
  ultimaExitosa: string | null
  /** La última revisión, haya andado o no. */
  ultimaRevision?: string | null
  error: string | null
}

/** El estado del envío en Tienda Nube, en palabras. */
export function textoEnvioTienda(envio: string | null | undefined): string {
  switch (envio) {
    case 'unshipped': return 'Embalado'
    case 'shipped': return 'Despachado'
    case 'delivered': return 'Entregado'
    case 'partially_packed': return 'Embalado en parte'
    case 'partially_fulfilled': return 'Despachado en parte'
    case 'unpacked': return 'Sin embalar'
    default: return 'Sin dato'
  }
}

/** «hace 3 min», «hace 2 h», «hace 1 día»; «recién» si pasó menos de un minuto. */
export function hace(f: string | null | undefined, ahora = Date.now()): string {
  if (!f) return ''
  const minutos = Math.max(0, Math.floor((ahora - new Date(f).getTime()) / 60000))
  if (minutos < 1) return 'recién'
  if (minutos < 60) return `hace ${minutos} min`
  const horas = Math.floor(minutos / 60)
  if (horas < 24) return `hace ${horas} h`
  const dias = Math.floor(horas / 24)
  return `hace ${dias} ${dias === 1 ? 'día' : 'días'}`
}

/** «Última revisión hace 3 min»: la de Tienda Nube, para la lista de pedidos. */
export function ultimaRevision(t: LecturaTienda | undefined, ahora = Date.now()): string | null {
  if (!t || t.estado === 'sinConectar' || t.estado === 'sinActivar') return null
  const f = t.ultimaRevision ?? t.ultimaExitosa
  if (!f) return 'Todavía no se revisó Tienda Nube'
  const texto = hace(f, ahora)
  return `Última revisión ${texto === 'recién' ? 'recién' : texto}`
}

export interface ListaPedidos {
  cuantos: Record<EstadoPedido, number>
  pedidos: FilaPedido[]
  tiendaNube?: LecturaTienda
}

/** «Retira · Empire Padel», «Envío · Punto de retiro»: siempre con el nombre de la forma de entrega si Tienda Nube lo da. */
export const textoEntrega = (p: { retiro: boolean; formaEntrega?: string | null }) =>
  [p.retiro ? 'Retira en el local' : 'Envío', p.formaEntrega].filter(Boolean).join(' · ')

/** Por qué la lista está vacía, según la lectura de Tienda Nube. */
export function motivoSinPedidos(t: LecturaTienda | undefined): string | null {
  switch (t?.estado) {
    case 'sinConectar': return 'Tienda Nube no está conectada: la conecta un administrador en la pantalla Tienda Nube.'
    case 'sinActivar': return 'La lectura de pedidos de Tienda Nube no está activada: la activa un administrador después del diagnóstico.'
    case 'sinRevisar': return 'La lectura de Tienda Nube todavía no hizo la primera revisión: en unos minutos aparecen los pedidos.'
    case 'conError': return `La lectura de Tienda Nube tiene un error${t.error ? `: ${t.error}` : ': avisale a un administrador'}.`
    case 'alDia': return 'Tienda Nube está al día: no hay pedidos pagados pendientes.'
    default: return null
  }
}

export interface LineaDetalle {
  id: string
  sku: string | null
  nombre: string
  variante: string | null
  cantidad: number
  vigente: boolean
  estado: EstadoLinea
  como: 'Codigo' | 'Variante' | 'Elegido' | null
  motivo: string | null
  controlado: number
  idVariante: number | null
  requerido: number
  retirado: number
  falta: number
  sobra: number
  articulo: ArticuloStock | null
  /** Si está marcado Local: lo que hay en el local según Dux. */
  local?: DatosLocal | null
  /** Lo que salió del local para esta línea («Sale del local»): cuenta como retirado. */
  delLocal?: number
  faltante?: string|null
  ubicaciones: { ubicacion: FichaUbicacion; cantidad: number; disponible?:number; reservado?:number; x?:number|null; y?:number|null }[]
}

/** Una ubicación con saldo de un producto del pedido. */
export type UbicacionLinea = LineaDetalle['ubicaciones'][number]

/** Dónde buscar un producto del pedido: en el depósito (numerado en el orden sugerido), en el local o sin ubicar. */
export interface Parada {
  linea: LineaDetalle
  /** El número en el mapa, en el orden sugerido. Sólo las del depósito. */
  numero: number | null
  tipo: 'deposito' | 'local' | 'sinUbicar'
  /** Dónde ir primero: lo reservado para esta línea, si no lo que más tiene disponible. */
  principal: UbicacionLinea | null
  /** Los otros lugares donde también hay. */
  otras: UbicacionLinea[]
  /** Cuántas sacar. */
  sacar: number
  /** Además del depósito, está marcado Local. */
  tambienLocal: boolean
}

/**
 * Lo que falta sacar del pedido, en el orden sugerido: el vecino más cercano desde la entrada, como el recorrido de varios
 * pedidos. Si un producto está en varios lugares, primero el reservado o sugerido. Después, lo del local y lo sin ubicar.
 */
export function paradasDelPedido(p: DetallePedido, planta?:string): Parada[] {
  const deposito: Parada[] = []
  const resto: Parada[] = []
  for (const l of p.lineas) {
    if (!l.vigente || l.estado !== 'Emparejada' || l.falta <= 0) continue
    const us = l.ubicaciones.filter(u=>!planta || u.ubicacion.plantaId===planta).sort((a, b) => (b.reservado ?? 0) - (a.reservado ?? 0)
      || (b.disponible ?? b.cantidad) - (a.disponible ?? a.cantidad) || a.ubicacion.codigo.localeCompare(b.ubicacion.codigo))
    if(planta && !us.length)continue
    const base = { linea: l, numero: null, sacar: l.falta, tambienLocal: !!l.local }
    if (us.length) deposito.push({ ...base, tipo: 'deposito', principal: us[0]!, otras: us.slice(1) })
    else resto.push({ ...base, tipo: l.local ? 'local' : 'sinUbicar', principal: null, otras: [] })
  }
  const orden: Parada[] = []
  let x = 0, y = 0
  while (deposito.length) {
    let mejor = 0, distancia = Infinity
    for (const [i, d] of deposito.entries()) {
      const u = d.principal!
      if (u.x == null || u.y == null) continue
      const dd = (u.x - x) ** 2 + (u.y - y) ** 2
      if (dd < distancia) { mejor = i; distancia = dd }
    }
    const parada = deposito.splice(mejor, 1)[0]!
    orden.push({ ...parada, numero: orden.length + 1 })
    x = parada.principal!.x ?? x
    y = parada.principal!.y ?? y
  }
  return [...orden, ...resto.sort((a, b) => (a.tipo === b.tipo ? 0 : a.tipo === 'local' ? -1 : 1))]
}

export function recorrido(pedidos:DetallePedido[], planta?:string) {
  const paradas=pedidos.flatMap(p=>p.lineas.flatMap(l=>l.ubicaciones
    .filter(u=>l.falta>0 && (u.reservado??0)>0 && (!planta || u.ubicacion.plantaId===planta))
    .map(u=>({pedido:p.id,numero:p.numero,linea:l.id,producto:nombreLinea(l), ...u}))))
  const orden:typeof paradas=[]
  let x=0,y=0
  while(paradas.length) {
    let mejor=0, distancia=Infinity
    for(const [i,u] of paradas.entries()) {
      if(u.x==null || u.y==null) continue
      const d=(u.x-x)**2+(u.y-y)**2
      if(d<distancia) {mejor=i; distancia=d}
    }
    const parada=paradas.splice(mejor,1)[0]!
    orden.push(parada)
    x=parada.x??x
    y=parada.y??y
  }
  return orden
}

export interface DetallePedido {
  despacho?:Despacho|null
  embalaje?: {
    inicio:string; actualizado:string; operario:string; version:number; pausado:boolean
    incidencias:string[]
    bultos:{codigo:string; contenido:Record<string,number>}[]
  } | null
  inicioPicking?:string|null
  ultimaActividad?:string|null
  id: string
  numero: number
  comprador: string | null
  creadoEnTienda: string
  pagadoEn: string | null
  retiro: boolean
  formaEntrega?: string | null
  /** El administrador que lo trajo a mano por número. */
  traidoPor?: string | null
  estado: EstadoPedido
  cancelado: boolean
  salioSinRegistrar: boolean
  estadoTienda: string | null
  pagoTienda: string | null
  envioTienda: string | null
  envioTiendaDesde?: string | null
  estadoDesde?: string
  armandoPor: string | null
  tomadoPorMi: boolean
  armadoPor: string | null
  armadoEn: string | null
  armadoPorMi: boolean
  controladoPor: string | null
  controladoEn: string | null
  controloQuienArmo: boolean
  despachadoPor: string | null
  despachadoEn: string | null
  hayQueDevolver: boolean
  completo: boolean
  nadaParaPreparar?: boolean
  lineas: LineaDetalle[]
}

/** «hace 3 h», desde que se pagó (o se creó, si no hay fecha de pago). */
export function antiguedad(p: Pick<FilaPedido, 'pagadoEn' | 'creadoEnTienda'>, ahora = Date.now()): string {
  const minutos = Math.max(0, Math.floor((ahora - new Date(p.pagadoEn ?? p.creadoEnTienda).getTime()) / 60000))
  if (minutos < 60) return `${minutos} min`
  const horas = Math.floor(minutos / 60)
  if (horas < 24) return `${horas} h`
  const dias = Math.floor(horas / 24)
  return `${dias} ${dias === 1 ? 'día' : 'días'}`
}

/** Las marcas que se ven en la lista, en orden de urgencia. */
export function marcas(p: FilaPedido): { texto: string; tipo: 'danger' | 'warn' | 'info' }[] {
  const m: { texto: string; tipo: 'danger' | 'warn' | 'info' }[] = []
  if (p.cancelado) m.push({ texto: 'Cancelado', tipo: 'danger' })
  if (p.hayQueDevolver) m.push({ texto: 'Hay que devolver', tipo: 'danger' })
  if (p.salioSinRegistrar) m.push({ texto: 'Falta registrar de dónde salió', tipo: 'danger' })
  // Embalado en Tienda Nube no es «salió»: se arma como siempre, pero conviene saberlo.
  if (!p.cancelado && p.envioTienda === 'unshipped' && p.estado !== 'Despachado') m.push({ texto: 'Embalado en Tienda Nube', tipo: 'info' })
  if (p.nadaParaPreparar) m.push({ texto: 'Nada para preparar', tipo: 'info' })
  if (p.porResolver) m.push({ texto: p.porResolver === 1 ? '1 producto por resolver' : `${p.porResolver} productos por resolver`, tipo: 'warn' })
  if (p.armandoPor && p.estado === 'Armando') m.push({ texto: `Lo arma ${p.armandoPor}`, tipo: 'info' })
  return m
}

/** Lo que se puede hacer con el local en una línea marcada Local. */
export type AccionLocal = 'sale' | 'volver' | 'deshacer'

/**
 * «Sale del local» lo usa quien tiene tomado el pedido (o cualquiera que arma, si salió sin registrar). Lo que salió se puede
 * deshacer antes del control; si el pedido se canceló o cambió y sobra, se confirma que volvió al local.
 */
export function accionesLocal(p: DetallePedido, l: LineaDetalle, puede: (permiso: string) => boolean): AccionLocal[] {
  if (!puede('pedidos.armar') || !l.local || l.estado !== 'Emparejada') return []
  const armando = (p.estado === 'PorPreparar' || p.estado === 'Armando') && p.tomadoPorMi
  const r: AccionLocal[] = []
  if (!p.cancelado && l.falta > 0 && (armando || p.salioSinRegistrar)) r.push('sale')
  const del = l.delLocal ?? 0
  if (del > 0 && l.sobra > 0) r.push('volver')
  else if (del > 0 && !p.cancelado && (armando || p.salioSinRegistrar || p.estado === 'Armado') && p.lineas.every(x => x.controlado === 0)) r.push('deshacer')
  return r
}

/** Lo que sobra y salió del depósito (vuelve a una ubicación); lo del local vuelve con «Volvió al local». */
export const sobraDelDeposito = (l: LineaDetalle) => Math.min(l.sobra, Math.max(0, l.retirado - (l.delLocal ?? 0)))

/** Qué se puede hacer con el pedido ahora, según el estado y quién mira. */
export type Accion = 'tomar' | 'armar' | 'controlar' | 'despachar' | 'registrarSalida' | 'cerrar' | 'nada'

export function accion(p: DetallePedido, puede: (permiso: string) => boolean): Accion {
  if (p.cancelado) return 'nada'
  if (p.salioSinRegistrar) return puede('pedidos.armar') ? 'registrarSalida' : 'nada'
  if (p.nadaParaPreparar) return puede('pedidos.emparejar') ? 'cerrar' : 'nada'
  switch (p.estado) {
    case 'PorPreparar':
    case 'Armando':
      if (!puede('pedidos.armar')) return 'nada'
      return p.tomadoPorMi ? 'armar' : 'tomar'
    case 'Armado': return puede('pedidos.controlar') ? 'controlar' : 'nada'
    case 'Controlado': return puede('pedidos.despachar') ? 'despachar' : 'nada'
    default: return 'nada'
  }
}

/** Las líneas que hay que mirar: las vigentes y las que ya no están pero tienen algo retirado. */
export const lineasVisibles = (p: DetallePedido) => p.lineas.filter(l => l.vigente || l.retirado !== 0)

export const porResolver = (l: LineaDetalle) => l.vigente && (l.estado === 'SinEmparejar' || l.estado === 'Kit')

/** Los códigos de las ubicaciones con saldo de lo que falta sacar, para el 3D. */
export function ubicacionesPendientes(p: DetallePedido): string[] {
  const codigos = new Set<string>()
  for (const l of p.lineas) if (l.falta > 0) for (const u of l.ubicaciones) codigos.add(u.ubicacion.codigo)
  return [...codigos].sort()
}

/** El texto que explica por qué un pedido cambió de lado o qué pasó, con el motivo de la API. */
export const MENSAJES_ERROR_CALLBACK: Record<string, string> = {
  sesion: 'Volviste de Tienda Nube sin una sesión de administrador. Ingresá y probá de nuevo.',
  estado: 'La autorización venció, ya se usó o se inició desde otra sesión. Tocá «Conectar» de nuevo.',
  aplicacion: 'Falta el App ID o el Client Secret.',
  canje: 'Tienda Nube no aceptó el código. Revisá el App ID y el Client Secret y probá de nuevo.',
  alcances: 'La aplicación no tiene los permisos «read_orders» y «read_products». Agregalos en el portal de socios.',
  otraTienda: 'Se autorizó otra tienda distinta de la que ya tiene pedidos leídos. No se cambió nada.',
}
