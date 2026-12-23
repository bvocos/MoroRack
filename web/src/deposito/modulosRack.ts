import type { Nicho } from './nichos'
import type { Estanteria } from './modelo'

export const largoInicial = 1.91
export interface MedidasUtiles { anchoUtilCm?: number | null; alturaUtilCm?: number | null }
export interface Ajuste extends MedidasUtiles { nivel: number; posicion: number }
export interface Tramo {
  largoM?: number | null
  niveles?: number | null
  divisiones?: Record<number, number> | null
  ajustes?: Ajuste[] | null
}
export interface Distribucion { nichos?: Nicho[] | null; ultimoNicho?: number; tramos?: Tramo[] | null; largoEspacioM?: number | null; ajustes: Ajuste[] }
export type Rack = Pick<Estanteria, 'ancho' | 'alto' | 'posicionesPorNivel' | 'niveles' | 'distribucion' | 'anchoUtilCm' | 'alturaUtilCm'>

export function conAjuste(d: Distribucion | null | undefined, cambio: Ajuste): Distribucion {
  const ajustes = (d?.ajustes ?? []).filter(a => a.nivel !== cambio.nivel || a.posicion !== cambio.posicion)
  if (cambio.anchoUtilCm != null || cambio.alturaUtilCm != null) ajustes.push({ ...cambio })
  return { ...d, ajustes }
}

// Las medidas indicadas son fijas. Solo los espacios sin medida se reparten el resto.
// Las proporciones se ajustan exclusivamente para dibujar un borrador incompatible.
function repartir(total: number, valores: (number | null | undefined)[]) {
  const libres = valores.filter(v => v == null).length
  const ocupados = valores.reduce<number>((s, v) => s + (v ?? 0), 0)
  const resto = total - ocupados
  const automatico = libres && resto > 0 ? resto / libres : total / valores.length
  const medidas = valores.map(v => v ?? automatico)
  const suma = medidas.reduce((s, v) => s + v, 0)
  const excede = suma > total * (1 + 1e-12)
  const factor = excede ? total / suma : 1
  return { medidas, dibujo: medidas.map(v => v * factor), excede }
}

export function distribuir(e: Rack, tramo?: Tramo) {
  const ajustes = new Map(e.distribucion?.ajustes.map(a => [a.nivel * 100 + a.posicion, a]))
  const paso = e.distribucion?.largoEspacioM
  const avisos: string[] = []
  const ancho = e.ancho * 100
  const alto = e.alto * 100
  if (!tramo && paso != null && paso * e.posicionesPorNivel > e.ancho * (1 + 1e-12))
    avisos.push('El largo por espacio multiplicado por las posiciones supera el largo total.')
  const filas = Array.from({ length: e.niveles }, (_, i) => {
    const nivel = i + 1
    const base = ajustes.get(nivel * 100)
    const porNivel = base?.anchoUtilCm ?? e.anchoUtilCm ?? ancho
    const altura = base?.alturaUtilCm ?? e.alturaUtilCm
    const cantidad = tramo?.divisiones?.[nivel] ?? e.posicionesPorNivel
    if (tramo && paso != null && paso * cantidad > e.ancho * (1+1e-12))
      avisos.push('El largo por espacio supera el disponible en el nivel ' + nivel)
    const celdas = Array.from({ length: cantidad }, (_, j) => ajustes.get(nivel * 100 + j + 1))
    const limite = Math.min(ancho, porNivel)
    const porEspacio = paso == null ? null : Math.min(paso * 100, limite / cantidad)
    const anchos = repartir(limite, celdas.map(c => c?.anchoUtilCm ?? porEspacio))
    if (porNivel > ancho * (1 + 1e-12) || anchos.excede)
      avisos.push('Nivel ' + nivel + ': el ancho solicitado supera el disponible.')
    const mayor = Math.max(...celdas.map(c => c?.alturaUtilCm ?? 0))
    if (altura != null && mayor > altura) avisos.push('Nivel ' + nivel + ': un espacio supera la altura útil del nivel.')
    const todas = celdas.every(c => c?.alturaUtilCm != null)
    return { nivel, altura: altura ?? (todas || mayor > alto / e.niveles ? mayor : null), celdas, anchos }
  })
  const alturas = repartir(alto, filas.map(f => f.altura))
  if (alturas.excede) avisos.push('La suma de las alturas supera el alto total del rack.')
  let base = 0
  const niveles = filas.map((f, i) => {
    const altura = alturas.medidas[i]!
    if (f.altura == null && f.celdas.some(c => (c?.alturaUtilCm ?? 0) > altura))
      avisos.push('Nivel ' + f.nivel + ': un espacio supera la altura disponible.')
    const altoDibujo = alturas.dibujo[i]! / 100
    const z = base
    base += altoDibujo
    let inicio = -f.anchos.dibujo.reduce((s, v) => s + v, 0) / 200
    const espacios = f.celdas.map((c, j) => {
      const anchoDibujo = f.anchos.dibujo[j]! / 100
      const x = inicio + anchoDibujo / 2
      inicio += anchoDibujo
      const alturaCm = c?.alturaUtilCm ?? altura
      return { x, anchoDibujo, altoDibujo: altoDibujo * Math.min(1, alturaCm / altura),
        anchoCm: f.anchos.medidas[j]!, alturaCm }
    })
    return { nivel: f.nivel, espacios, z, altoDibujo, alturaCm: altura }
  })
  return { niveles, avisos }
}

// Índice de tramo desde cero. Las posiciones 1..99 del primer tramo conservan su clave.
export const posicionFisica = (indice:number, posicion:number) => indice * 100 + posicion
export function tramosDe(e: Rack) {
  const lista = e.distribucion?.tramos ?? [{}]
  const largos = repartir(e.ancho, lista.map(t => t.largoM))
  let inicio = -e.ancho/2
  return lista.map((t, indice) => {
    const ancho = largos.dibujo[indice]!
    const x = inicio + ancho/2
    inicio += ancho
    const niveles = t.niveles ?? e.niveles
    const ajustes = t.ajustes ?? e.distribucion?.ajustes ?? []
    const datos = distribuir({ ...e, ancho, niveles, distribucion:{ ...e.distribucion, ajustes } }, e.distribucion?.tramos ? t : undefined)
    if (!indice && largos.excede) datos.avisos.unshift('Los tramos superan el largo exterior.')
    return { ...datos, indice, ancho, largo:largos.medidas[indice]!, x, ajustes }
  })
}
export const avisosDe = (e:Rack) => tramosDe(e).flatMap(t => t.avisos.map(a => e.distribucion?.tramos ? 'Tramo '+(t.indice+1)+' · '+a : a))
