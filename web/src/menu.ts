/** El menú principal: qué secciones hay, en qué grupo y quién las ve. Lo usan el menú lateral, el desplegable y la barra de abajo. */

export interface Seccion {
  a: string
  texto: string
  icono: string
  /** Quién la ve: el permiso de la ruta o sólo el Administrador (como en router.ts). */
  ve: (p: Permisos) => boolean
}

export interface Grupo { titulo: string; secciones: Seccion[] }

export interface Permisos { puede: (permiso: string) => boolean; esAdministrador: () => boolean }

const siempre = () => true
const con = (permiso: string) => (p: Permisos) => p.puede(permiso)
const administrador = (p: Permisos) => p.esAdministrador()

export const GRUPOS: Grupo[] = [
  { titulo: 'Trabajo diario', secciones: [
    { a: '/', texto: 'Inicio', icono: 'pi pi-home', ve: siempre },
    { a: '/pedidos', texto: 'Pedidos', icono: 'pi pi-shopping-bag', ve: con('pedidos.ver') },
    { a: '/stock', texto: 'Stock', icono: 'pi pi-box', ve: con('stock.ver') },
    { a: '/local', texto: 'Local', icono: 'pi pi-shop', ve: con('stock.ver') },
    { a: '/productos', texto: 'Productos', icono: 'pi pi-tags', ve: con('productos.ver') },
  ] },
  { titulo: 'Depósito', secciones: [
    { a: '/deposito', texto: 'Plano', icono: 'pi pi-map', ve: con('deposito.ver') },
    { a: '/deposito/etiquetas', texto: 'Etiquetas', icono: 'pi pi-qrcode', ve: con('deposito.etiquetas') },
  ] },
  { titulo: 'Administración', secciones: [
    { a: '/dux', texto: 'Dux', icono: 'pi pi-database', ve: administrador },
    { a: '/tienda-nube', texto: 'Tienda Nube', icono: 'pi pi-cloud', ve: administrador },
    { a: '/usuarios', texto: 'Usuarios', icono: 'pi pi-users', ve: administrador },
    { a: '/auditoria', texto: 'Auditoría', icono: 'pi pi-history', ve: con('auditoria.ver') },
  ] },
]

/** Lo que esa persona puede abrir. Un grupo sin secciones no aparece. */
export function gruposVisibles(p: Permisos, grupos: Grupo[] = GRUPOS): Grupo[] {
  return grupos.map((g) => ({ ...g, secciones: g.secciones.filter((s) => s.ve(p)) })).filter((g) => g.secciones.length > 0)
}

/**
 * La sección a la que pertenece una dirección: la más larga que la contiene por tramos enteros. Un pedido abierto marca Pedidos,
 * las etiquetas marcan Etiquetas (no Plano) e Inicio sólo se marca en Inicio.
 */
export function seccionActiva(ruta: string, secciones: Pick<Seccion, 'a'>[]): string | null {
  let mejor: string | null = null
  for (const { a } of secciones) {
    const contiene = a === '/' ? ruta === '/' : ruta === a || ruta.startsWith(a + '/')
    if (contiene && (mejor === null || a.length > mejor.length)) mejor = a
  }
  return mejor
}

/** Los accesos de la barra de abajo del celular; «Más» abre el menú completo. */
export const ACCESOS_CELULAR = ['/', '/pedidos', '/stock']

export const CLAVE_PLEGADO = 'mororack.menu.plegado'

/** Lo que eligió la persona en este navegador. Sin elección, desplegado. */
export function leerPlegado(almacen: Pick<Storage, 'getItem'> = localStorage): boolean {
  try { return almacen.getItem(CLAVE_PLEGADO) === 'si' } catch { return false }
}

export function guardarPlegado(plegado: boolean, almacen: Pick<Storage, 'setItem'> = localStorage) {
  try { almacen.setItem(CLAVE_PLEGADO, plegado ? 'si' : 'no') } catch { /* sin almacenamiento: vale sólo esta vez */ }
}
