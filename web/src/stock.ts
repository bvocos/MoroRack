/** Stock por ubicación: lo que no depende de la pantalla (lecturas, cantidades y los pasos de guardar, mover y retirar). */

export type Modo = 'guardar' | 'mover' | 'retirar' | 'consultar'
export type TipoUbicacion = 'rack' | 'modular' | 'cajones' | 'zona'

export interface FichaUbicacion {
  id: string
  codigo: string
  tipo: TipoUbicacion
  descripcion: string
  activa: boolean
  /** Va un solo artículo (racks, modulares y cajones); en las zonas se mezcla. */
  unArticulo: boolean
  estanteriaId: string | null
  zonaId: string | null
}

export interface ArticuloStock {
  id: string
  codigo: string
  nombre: string
  talle: string | null
  color: string | null
  codigosBarra: string[]
  stockDux: number | null
  activo: boolean
  noSeGuarda: boolean
  ubicacionFija: { id: string; codigo: string | null } | null
}

export type Lectura =
  | { tipo: 'ubicacion'; ubicacion: FichaUbicacion }
  | { tipo: 'articulo'; articulos: ArticuloStock[] }
  | { tipo: 'mesa' | 'mueble' | 'inactiva' | 'nada'; mensaje: string }

export const CANTIDAD_MAXIMA = 1_000_000

/**
 * Una cantidad escrita a mano: con coma o con punto decimal (el teclado numérico de la tablet pone punto), hasta tres
 * decimales y sin separador de miles. «1.000» es uno, no mil: para mil se escribe «1000».
 */
export function leerCantidad(texto: string): number | null {
  const limpio = texto.trim().replace(/\s/g, '')
  if (!/^\d+([.,]\d{1,3})?$/.test(limpio) && !/^[.,]\d{1,3}$/.test(limpio)) return null
  const n = Number(limpio.replace(',', '.'))
  return n > 0 && n <= CANTIDAD_MAXIMA ? n : null
}

/** «*3», «x3» o «×3» en el campo de lectura: la cantidad del próximo producto, sin tocar el mouse. */
export function cantidadEscrita(texto: string): number | null {
  const m = /^\s*[*x×]\s*(\S+)\s*$/i.exec(texto)
  return m ? leerCantidad(m[1]!) : null
}

/**
 * Lo que manda la pistola: el código y un Enter (a veces un Tab). Se sacan los espacios y los caracteres de control que
 * agregan algunos lectores (prefijos AIM como «]C1», separadores GS).
 */
export function limpiarLectura(texto: string): string {
  // eslint-disable-next-line no-control-regex
  return texto.replace(/[\x00-\x1f\x7f]/g, '').replace(/^\][A-Za-z]\d/, '').trim()
}

const formato = new Intl.NumberFormat('es-AR', { maximumFractionDigits: 3 })
export const verCantidad = (n: number) => formato.format(n)

/** «Talle 41.5, Blanco», o vacío si no tiene variantes. */
export function variante(a: Pick<ArticuloStock, 'talle' | 'color'>): string {
  return [a.talle && `Talle ${a.talle}`, a.color].filter(Boolean).join(', ')
}

export function nombreCompleto(a: Pick<ArticuloStock, 'codigo' | 'talle' | 'color'>): string {
  return [a.codigo, a.talle, a.color].filter(Boolean).join(' ')
}

// ——— Los pasos ———

/** Dónde se está trabajando: en guardar sólo hay destino; en retirar, origen; en mover, los dos. */
export interface Paso {
  modo: Modo
  origen: FichaUbicacion | null
  destino: FichaUbicacion | null
}

export const pasoInicial = (modo: Modo): Paso => ({ modo, origen: null, destino: null })

/** Se escaneó una ubicación. En mover, la primera es de dónde sale y la segunda a dónde va; una tercera empieza de nuevo. */
export function conUbicacion(p: Paso, u: FichaUbicacion): Paso {
  switch (p.modo) {
    case 'guardar': return { ...p, destino: u }
    case 'retirar': return { ...p, origen: u }
    case 'mover':
      if (!p.origen || p.destino) return { ...p, origen: u, destino: null }
      return p.origen.id === u.id ? p : { ...p, destino: u }
    default: return p
  }
}

/** Qué falta antes de poder escanear productos, o null si está listo. */
export function falta(p: Paso): string | null {
  switch (p.modo) {
    case 'guardar': return p.destino ? null : 'Escaneá la ubicación donde vas a guardar.'
    case 'retirar': return p.origen ? null : 'Escaneá la ubicación de donde sacás.'
    case 'mover':
      if (!p.origen) return 'Escaneá la ubicación de donde sale.'
      return p.destino ? null : `Ahora escaneá a dónde va lo de ${p.origen.codigo}.`
    default: return null
  }
}

/** Lo que se le pide a la API por cada producto leído. */
export function pedidoDe(p: Paso, articuloId: string, cantidad: number, otroArticulo = false) {
  if (falta(p)) return null
  return { articuloId, cantidad, desdeId: p.origen?.id ?? null, haciaId: p.destino?.id ?? null, otroArticulo }
}

/** La indicación de arriba del campo. */
export function indicacion(p: Paso): string {
  if (p.modo === 'consultar') return 'Escaneá una ubicación o un producto.'
  return falta(p) ?? (p.modo === 'guardar' ? `Escaneá los productos que guardás en ${p.destino!.codigo}.`
    : p.modo === 'retirar' ? `Escaneá los productos que sacás de ${p.origen!.codigo}.`
    : `Escaneá los productos que pasan de ${p.origen!.codigo} a ${p.destino!.codigo}.`)
}
