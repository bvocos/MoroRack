import { getCurrentInstance, onBeforeUnmount, reactive } from 'vue'
import type { Router } from 'vue-router'
import { CAMBIOS_SIN_GUARDAR } from './deposito/modelo'

/**
 * Cuando se publica una versión nueva, los archivos de las pantallas cambian de nombre y los viejos dejan de existir.
 * Quien tenía MoroRack abierto pide uno viejo al cambiar de pantalla y recibe un 404. Entonces se recarga una sola vez en
 * la dirección a la que iba la persona. Si vuelve a fallar, o si se perdería trabajo, se avisa y la persona decide.
 */

/** Lo que dice el navegador cuando no puede traer el archivo de una pantalla (Chromium, Firefox, Safari y Vite). */
const FALLA_DE_CARGA = /Failed to fetch dynamically imported module|error loading dynamically imported module|Importing a module script failed|Unable to preload CSS|Loading (CSS )?chunk .* failed/i

export function esFallaDeCarga(error: unknown): boolean {
  const mensaje = error instanceof Error ? error.message : String(error ?? '')
  return FALLA_DE_CARGA.test(mensaje)
}

/** Cada pantalla con trabajo que se perdería al recargar dice qué es, o null si no hay nada. */
type Trabajo = () => string | null
const trabajos = new Set<Trabajo>()

export function registrarTrabajo(trabajo: Trabajo): () => void {
  trabajos.add(trabajo)
  return () => { trabajos.delete(trabajo) }
}

/** Lo mismo, atado a la vida del componente. */
export function usarTrabajoPendiente(trabajo: Trabajo) {
  const quitar = registrarTrabajo(trabajo)
  if (getCurrentInstance()) onBeforeUnmount(quitar)
}

/** El plano marca sus cambios sin guardar en localStorage (lo ven Etiquetas y las otras pestañas). */
function planoSinGuardar(desde: string): string | null {
  if (desde !== '/deposito') return null
  try { return localStorage.getItem(CAMBIOS_SIN_GUARDAR) !== null ? 'cambios sin guardar en el plano' : null }
  catch { return null }
}

export function trabajoPendiente(desde: string): string[] {
  const lista = [...trabajos].map(t => t()).filter((t): t is string => !!t)
  const plano = planoSinGuardar(desde)
  return plano ? [plano, ...lista] : lista
}

export interface AvisoVersion {
  visible: boolean
  /** La dirección a la que iba la persona. */
  destino: string
  /** Lo que se perdería al recargar. Vacío: ya se recargó una vez o no hay conexión. */
  pendiente: string[]
}
export const avisoVersion = reactive<AvisoVersion>({ visible: false, destino: '/', pendiente: [] })

/** Marca de «ya se recargó una vez»: dura poco, así una versión nueva de mañana vuelve a recargar sola. */
export const CLAVE_RECARGA = 'mororack.recargaPorVersion'
const VIGENCIA_MS = 2 * 60_000

export interface Entorno {
  recargar: (destino: string) => void
  almacen: Pick<Storage, 'getItem' | 'setItem' | 'removeItem'>
  /** Si el servidor contesta: sin conexión, recargar dejaría la pantalla del navegador sin MoroRack. */
  servidorResponde: () => Promise<boolean>
  ahora: () => number
}

async function servidorResponde(): Promise<boolean> {
  if (typeof navigator !== 'undefined' && navigator.onLine === false) return false
  try { return (await fetch('/', { method: 'HEAD', cache: 'no-store' })).ok }
  catch { return false }
}

const entornoNavegador = (): Entorno => ({
  recargar: (destino) => window.location.assign(destino),
  almacen: window.sessionStorage,
  servidorResponde,
  ahora: () => Date.now(),
})

function yaSeRecargo(e: Entorno): boolean {
  try {
    const marca = Number(e.almacen.getItem(CLAVE_RECARGA))
    return Number.isFinite(marca) && marca > 0 && e.ahora() - marca < VIGENCIA_MS
  } catch { return true }
}

function mostrar(destino: string, pendiente: string[]) {
  Object.assign(avisoVersion, { visible: true, destino, pendiente })
}

/** Falló la carga de la pantalla `destino` estando en `desde`. Devuelve lo que se hizo. */
export async function alFallarLaCarga(destino: string, desde: string, e: Entorno = entornoNavegador()): Promise<'recarga' | 'aviso'> {
  const pendiente = trabajoPendiente(desde)
  if (pendiente.length) { mostrar(destino, pendiente); return 'aviso' }
  if (yaSeRecargo(e) || !(await e.servidorResponde())) { mostrar(destino, []); return 'aviso' }
  try { e.almacen.setItem(CLAVE_RECARGA, String(e.ahora())) }
  catch { mostrar(destino, []); return 'aviso' }
  e.recargar(destino)
  return 'recarga'
}

/** Una pantalla abrió bien: la próxima falla puede volver a recargar sola. */
export function cargaBien(e: Pick<Entorno, 'almacen'> = { almacen: window.sessionStorage }) {
  try { e.almacen.removeItem(CLAVE_RECARGA) } catch { /* sin sessionStorage no hay marca */ }
}

/** El botón del aviso: lo pide la persona, así que no cuenta como la recarga automática. */
export function recargarAhora(e: Entorno = entornoNavegador()) {
  cargaBien(e)
  e.recargar(avisoVersion.destino)
}

export function vigilarVersiones(router: Router) {
  router.onError((error, destino) => {
    if (!esFallaDeCarga(error)) return
    void alFallarLaCarga(destino.fullPath, router.currentRoute.value.path)
  })
  router.afterEach((_a, _de, falla) => {
    if (falla) return
    cargaBien()
    avisoVersion.visible = false
  })
}
