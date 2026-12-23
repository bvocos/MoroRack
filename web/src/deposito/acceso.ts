import type { Estanteria } from './modelo'

export interface FondoRack {
  nivel: number
  posicion: number
  frenteCm: number
  reversoCm: number
}
export interface AccesoRack { pasilloB: number; fondos: FondoRack[] }
export type Cara = 'A' | 'B' | 'AB'
type Mueble = Pick<Estanteria, 'mueble'>
export const accesoDe = (e: Mueble) => e.mueble?.tipo === 'Rack' ? e.mueble.acceso : null
export const separada = (f: FondoRack) => f.frenteCm > 0 && f.reversoCm > 0
export const adicionales = (e: Mueble) => accesoDe(e)?.fondos.filter(separada).length ?? 0
export const minimoFondo = (e: Mueble) =>
  accesoDe(e)?.fondos.reduce((max, f) => Math.max(max, f.frenteCm + f.reversoCm), 0) ?? 0

export function errorAcceso(e: Estanteria) {
  const acceso = accesoDe(e)
  if (!acceso) return null
  if (!Number.isInteger(acceso.pasilloB) || acceso.pasilloB < 1 || acceso.pasilloB > 99) return 'El pasillo B debe estar entre 1 y 99.'
  for (const f of acceso.fondos) {
    const t = e.distribucion?.tramos?.[Math.floor(f.posicion/100)]
    if ((!t && f.posicion > 99) || f.nivel > (t?.niveles ?? e.niveles) || f.posicion%100 > (t?.divisiones?.[f.nivel] ?? e.posicionesPorNivel))
      return 'Quitá la asignación del nivel ' + f.nivel + ', espacio ' + f.posicion + ' antes de reducir la distribución.'
    const suma = f.frenteCm + f.reversoCm
    if (!Number.isFinite(suma) || suma <= 0 || f.frenteCm < 0 || f.reversoCm < 0 || suma > e.profundidad * 100 * (1 + 1e-12))
      return 'Revisá las profundidades del nivel ' + f.nivel + ', espacio ' + f.posicion + '. La suma debe ser positiva y caber en el rack.'
  }
  return null
}

// La clave de B sólo se necesita cuando existen dos ubicaciones independientes.
export function regionesDe(e: Mueble & { profundidad: number }) {
  const acceso = accesoDe(e)
  const indice = new Map(acceso?.fondos.map(f => [f.nivel + '/' + f.posicion, f]))
  const total = e.profundidad * 100
  return (nivel: number, posicion: number) => {
    const f = indice.get(nivel + '/' + posicion)
    if (!f) return [{ cara: (acceso ? 'AB' : 'A') as Cara, cm: total, centroY: 0, segunda: false }]
    const regiones: { cara: Cara; cm: number; centroY: number; segunda: boolean }[] = []
    if (f.frenteCm) regiones.push({ cara: 'A', cm: f.frenteCm, centroY: (total - f.frenteCm) / 200, segunda: false })
    if (f.reversoCm) regiones.push({ cara: 'B', cm: f.reversoCm, centroY: (f.reversoCm - total) / 200, segunda: separada(f) })
    return regiones
  }
}

export function asignar(e: Estanteria, nivel: number, posicion: number, valores: Pick<FondoRack, 'frenteCm' | 'reversoCm'> | null, indice = 0) {
  const acceso = accesoDe(e)!
  const t = e.distribucion?.tramos?.[indice]
  const fondos = acceso.fondos.filter(f => f.nivel !== nivel || Math.floor(f.posicion/100) !== indice || (posicion && f.posicion%100 !== posicion))
  if (valores) {
    for (let i = 1; i <= (t?.divisiones?.[nivel] ?? e.posicionesPorNivel); i++)
      if (!posicion || posicion === i) fondos.push({ nivel, posicion: indice*100+i, ...valores })
  }
  return { ...acceso, fondos }
}
