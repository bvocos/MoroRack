import type { Punto } from './modelo'

/**
 * La forma real del depósito: un polígono cerrado, con los puntos en orden (el último se une con el primero). Las mismas
 * reglas que la API, para avisar antes de guardar.
 */

export const MINIMO_PUNTOS = 3
export const MAXIMO_PUNTOS = 100
export const COORDENADA_MAXIMA = 500
const TOLERANCIA = 1e-9

/** El contorno, o el rectángulo de ancho por largo si no tiene. */
export function formaDelPlano(p: { ancho: number; largo: number; contorno?: Punto[] | null }): Punto[] {
  if (p.contorno?.length) return p.contorno
  return [{ x: 0, y: 0 }, { x: p.ancho, y: 0 }, { x: p.ancho, y: p.largo }, { x: 0, y: p.largo }]
}

/** Al milímetro, como lo guarda la API. */
export const redondear = (v: number) => Math.round(v * 1000) / 1000 + 0

/** Lo que ocupa: el ancho y el largo del plano con contorno. */
export function limites(puntos: Punto[]): { ancho: number; largo: number } {
  return { ancho: Math.max(...puntos.map((p) => p.x)), largo: Math.max(...puntos.map((p) => p.y)) }
}

/** Área con signo (fórmula del cordón). */
export function area(puntos: Punto[]): number {
  let suma = 0
  for (let i = 0; i < puntos.length; i++) {
    const [p, q] = [puntos[i]!, puntos[(i + 1) % puntos.length]!]
    suma += p.x * q.y - q.x * p.y
  }
  return suma / 2
}

const cruz = (o: Punto, a: Punto, b: Punto) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x)
const sobre = (a: Punto, b: Punto, p: Punto) =>
  Math.min(a.x, b.x) - TOLERANCIA <= p.x && p.x <= Math.max(a.x, b.x) + TOLERANCIA &&
  Math.min(a.y, b.y) - TOLERANCIA <= p.y && p.y <= Math.max(a.y, b.y) + TOLERANCIA

/** Si dos segmentos tienen algún punto en común, aunque sea un extremo. */
export function seTocan(a1: Punto, a2: Punto, b1: Punto, b2: Punto): boolean {
  const [d1, d2, d3, d4] = [cruz(b1, b2, a1), cruz(b1, b2, a2), cruz(a1, a2, b1), cruz(a1, a2, b2)]
  const lados = (u: number, v: number) => (u > TOLERANCIA && v < -TOLERANCIA) || (u < -TOLERANCIA && v > TOLERANCIA)
  if (lados(d1, d2) && lados(d3, d4)) return true
  return (Math.abs(d1) <= TOLERANCIA && sobre(b1, b2, a1)) || (Math.abs(d2) <= TOLERANCIA && sobre(b1, b2, a2)) ||
    (Math.abs(d3) <= TOLERANCIA && sobre(a1, a2, b1)) || (Math.abs(d4) <= TOLERANCIA && sobre(a1, a2, b2))
}

/** El primer par de lados que se tocan sin ser vecinos, o dos vecinos que vuelven uno sobre el otro. El lado i va del punto i al siguiente. */
export function ladosQueSeCruzan(puntos: Punto[]): [number, number] | null {
  const n = puntos.length
  for (let i = 0; i < n; i++)
    for (let j = i + 1; j < n; j++) {
      const [a1, a2, b1, b2] = [puntos[i]!, puntos[(i + 1) % n]!, puntos[j]!, puntos[(j + 1) % n]!]
      const vecinos = j === i + 1 || (i === 0 && j === n - 1)
      if (!vecinos) { if (seTocan(a1, a2, b1, b2)) return [i, j]; continue }
      const [comun, otroA, otroB] = j === i + 1 ? [a2, a1, b2] : [a1, a2, b1]
      if (Math.abs(cruz(comun, otroA, otroB)) < TOLERANCIA &&
        (otroA.x - comun.x) * (otroB.x - comun.x) + (otroA.y - comun.y) * (otroB.y - comun.y) > 0) return [i, j]
    }
  return null
}

const iguales = (a: Punto, b: Punto) => a.x === b.x && a.y === b.y

/** El problema del contorno, o null si está bien. Los mismos textos que la API. */
export function errorContorno(puntos: Punto[]): string | null {
  if (puntos.length < MINIMO_PUNTOS || puntos.length > MAXIMO_PUNTOS) return `El contorno lleva de ${MINIMO_PUNTOS} a ${MAXIMO_PUNTOS} puntos.`
  const i = puntos.findIndex((p) => !Number.isFinite(p.x) || !Number.isFinite(p.y) || p.x < 0 || p.y < 0 || p.x > COORDENADA_MAXIMA || p.y > COORDENADA_MAXIMA)
  if (i >= 0) return `El punto ${i + 1} del contorno tiene que estar entre 0 y ${COORDENADA_MAXIMA} metros.`
  for (let k = 0; k < puntos.length; k++) {
    const s = (k + 1) % puntos.length
    if (iguales(puntos[k]!, puntos[s]!)) return `Los puntos ${k + 1} y ${s + 1} del contorno son el mismo.`
  }
  const cruce = ladosQueSeCruzan(puntos)
  if (cruce) return `Los lados ${cruce[0] + 1} y ${cruce[1] + 1} del contorno se cruzan.`
  if (Math.abs(area(puntos)) < 0.01) return 'El contorno no encierra ninguna superficie.'
  return null
}

/** El largo de cada pared: la i va del punto i al siguiente. */
export const largosDeParedes = (puntos: Punto[]) =>
  puntos.map((p, i) => { const q = puntos[(i + 1) % puntos.length]!; return Math.hypot(q.x - p.x, q.y - p.y) })

/** Si el punto está adentro (par-impar). En el borde puede dar cualquiera de los dos: para eso está {@link superficieFuera}. */
export function adentro(p: Punto, poligono: Punto[]): boolean {
  let dentro = false
  for (let i = 0, j = poligono.length - 1; i < poligono.length; j = i++) {
    const [a, b] = [poligono[i]!, poligono[j]!]
    if ((a.y > p.y) !== (b.y > p.y) && p.x < ((b.x - a.x) * (p.y - a.y)) / (b.y - a.y) + a.x) dentro = !dentro
  }
  return dentro
}

/** Recorta el polígono (puede ser cóncavo) con uno convexo (Sutherland-Hodgman). El área del resultado es la de la intersección. */
function recortar(sujeto: Punto[], convexo: Punto[]): Punto[] {
  const sentido = Math.sign(area(convexo)) || 1
  let salida = sujeto
  for (let i = 0; i < convexo.length && salida.length; i++) {
    const [a, b] = [convexo[i]!, convexo[(i + 1) % convexo.length]!]
    const dentro = (p: Punto) => cruz(a, b, p) * sentido >= 0
    const corte = (p: Punto, q: Punto): Punto => {
      const [dp, dq] = [cruz(a, b, p), cruz(a, b, q)]
      const t = dp / (dp - dq)
      return { x: p.x + (q.x - p.x) * t, y: p.y + (q.y - p.y) * t }
    }
    const entrada = salida
    salida = []
    for (let k = 0; k < entrada.length; k++) {
      const [p, q] = [entrada[k]!, entrada[(k + 1) % entrada.length]!]
      if (dentro(q)) { if (!dentro(p)) salida.push(corte(p, q)); salida.push(q) }
      else if (dentro(p)) salida.push(corte(p, q))
    }
  }
  return salida
}

/**
 * Cuántos m² de una pieza (sus cuatro esquinas, ya giradas) quedan fuera del depósito. Con formas cóncavas no alcanza
 * con mirar las esquinas: una estantería puede tenerlas todas adentro y cruzar el patio. Apoyada en la pared da 0.
 */
export function superficieFuera(esquinas: Punto[], poligono: Punto[]): number {
  return Math.max(0, Math.abs(area(esquinas)) - Math.abs(area(recortar(poligono, esquinas))))
}

/** Más de 1 cm² afuera: menos que eso es redondeo. */
export const quedaFuera = (esquinas: Punto[], poligono: Punto[]) => superficieFuera(esquinas, poligono) > 1e-4

export interface PuntosLeidos { puntos: Punto[]; errores: { linea: number; texto: string }[] }

/**
 * Lo pegado: un punto por línea, «x; y». Acepta coma o punto decimal, y también un tabulador entre los dos (al copiar
 * dos columnas de una planilla). Las líneas vacías no cuentan.
 */
export function leerPuntos(texto: string): PuntosLeidos {
  const puntos: Punto[] = []
  const errores: PuntosLeidos['errores'] = []
  texto.split(/\r?\n/).forEach((linea, i) => {
    const limpia = linea.trim()
    if (!limpia) return
    const partes = limpia.split(/\s*[;\t]\s*/)
    const valor = (s: string | undefined) => (s !== undefined && /^-?\d+([.,]\d+)?$/.test(s) ? Number(s.replace(',', '.')) : NaN)
    const [x, y] = [valor(partes[0]), valor(partes[1])]
    if (partes.length !== 2 || !Number.isFinite(x) || !Number.isFinite(y)) errores.push({ linea: i + 1, texto: limpia })
    else puntos.push({ x: redondear(x), y: redondear(y) })
  })
  return { puntos, errores }
}

/** Para mostrar y copiar: «6,9; 2,25». */
export const escribirPuntos = (puntos: Punto[]) =>
  puntos.map((p) => `${p.x.toLocaleString('es-AR', { maximumFractionDigits: 3 })}; ${p.y.toLocaleString('es-AR', { maximumFractionDigits: 3 })}`).join('\n')

/** Agrega un punto en el medio del lado i (entre el punto i y el siguiente). */
export function partirLado(puntos: Punto[], lado: number): Punto[] {
  const [p, q] = [puntos[lado]!, puntos[(lado + 1) % puntos.length]!]
  const medio = { x: redondear((p.x + q.x) / 2), y: redondear((p.y + q.y) / 2) }
  return [...puntos.slice(0, lado + 1), medio, ...puntos.slice(lado + 1)]
}
