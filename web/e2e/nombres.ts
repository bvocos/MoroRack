import { ITEMS } from './duxFalso'

/**
 * Cómo se ve un producto del Dux falso en pantalla: nombre, talle y color, y el código de barras más chico. Las pantallas no
 * muestran el código de Dux; las pruebas lo siguen usando para elegir el producto.
 */
export function visible(cod: string, variante?: { talle?: string | null; color?: string | null }): string {
  const item = ITEMS.find((i) => i.cod === cod)
  if (!item) throw new Error(`No hay ${cod} en el Dux falso.`)
  const detalle = item.detalles?.find((d) => (variante?.talle === undefined || d.talle === variante.talle) && (variante?.color === undefined || d.color === variante.color))
  if (item.detalles && !detalle) throw new Error(`${cod} no tiene esa variante.`)
  const barras = detalle ? [detalle.barras] : item.barras ?? []
  const chico = [...barras].sort((a, b) => a.length - b.length || a.localeCompare(b))[0]
  const base = [item.nombre, detalle?.talle, detalle?.color].filter(Boolean).join(' ')
  return chico ? `${base} · ${chico}` : base
}
