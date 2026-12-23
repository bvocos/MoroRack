import type { Estanteria } from './modelo'

export const largoInicial = 1.91
export interface MedidasUtiles { anchoUtilCm?: number | null; alturaUtilCm?: number | null }
export interface Ajuste extends MedidasUtiles { nivel: number; posicion: number }
export interface Distribucion { largoEspacioM?: number | null; ajustes: Ajuste[] }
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

export function distribuir(e: Rack) {
  const ajustes = new Map(e.distribucion?.ajustes.map(a => [a.nivel * 100 + a.posicion, a]))
  const paso = e.distribucion?.largoEspacioM
  const avisos: string[] = []
  const ancho = e.ancho * 100
  const alto = e.alto * 100
  if (paso != null && paso * e.posicionesPorNivel > e.ancho * (1 + 1e-12))
    avisos.push('El largo por espacio multiplicado por las posiciones supera el largo total.')
  const filas = Array.from({ length: e.niveles }, (_, i) => {
    const nivel = i + 1
    const base = ajustes.get(nivel * 100)
    const porNivel = base?.anchoUtilCm ?? e.anchoUtilCm ?? ancho
    const altura = base?.alturaUtilCm ?? e.alturaUtilCm
    const celdas = Array.from({ length: e.posicionesPorNivel }, (_, j) => ajustes.get(nivel * 100 + j + 1))
    const limite = Math.min(ancho, porNivel)
    const porEspacio = paso == null ? null : Math.min(paso * 100, limite / e.posicionesPorNivel)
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
