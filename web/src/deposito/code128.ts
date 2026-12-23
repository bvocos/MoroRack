/**
 * Code 128, juego B (letras, números y signos: todo lo que lleva un código de ubicación). Devuelve los anchos en
 * módulos, empezando por una barra y alternando con espacios; quien dibuja elige cuánto mide un módulo.
 */

/** Los 107 símbolos: anchos de barra, espacio, barra, espacio, barra, espacio (el 106, el de parada, lleva una barra más). */
const SIMBOLOS = [
  '212222', '222122', '222221', '121223', '121322', '131222', '122213', '122312', '132212', '221213',
  '221312', '231212', '112232', '122132', '122231', '113222', '123122', '123221', '223211', '221132',
  '221231', '213212', '223112', '312131', '311222', '321122', '321221', '312212', '322112', '322211',
  '212123', '212321', '232121', '111323', '131123', '131321', '112313', '132113', '132311', '211313',
  '231113', '231311', '112133', '112331', '132131', '113123', '113321', '133121', '313121', '211331',
  '231131', '213113', '213311', '213131', '311123', '311321', '331121', '312113', '312311', '332111',
  '314111', '221411', '431111', '111224', '111422', '121124', '121421', '141122', '141221', '112214',
  '112412', '122114', '122411', '142112', '142211', '241211', '221114', '413111', '241112', '134111',
  '111242', '121142', '121241', '114212', '124112', '124211', '411212', '421112', '421211', '212141',
  '214121', '412121', '111143', '111341', '131141', '114113', '114311', '411113', '411311', '113141',
  '114131', '311141', '411131', '211412', '211214', '211232', '2331112',
]
const INICIO_B = 104
const PARADA = 106

/** La zona de silencio que pide la norma a cada lado: diez módulos como mínimo. */
export const SILENCIO = 10

export interface Barras {
  /** Anchos en módulos, alternando barra y espacio, sin la zona de silencio. */
  anchos: number[]
  /** Módulos del código, sin la zona de silencio. */
  modulos: number
}

export function code128(texto: string): Barras {
  if (!texto) throw new Error('No hay nada para codificar.')
  const valores = [...texto].map((c) => {
    const n = c.charCodeAt(0)
    if (n < 32 || n > 127) throw new Error(`«${c}» no entra en Code 128 B.`)
    return n - 32
  })
  const control = (INICIO_B + valores.reduce((suma, v, i) => suma + v * (i + 1), 0)) % 103
  const anchos = [INICIO_B, ...valores, control, PARADA].flatMap((v) => [...SIMBOLOS[v]!].map(Number))
  return { anchos, modulos: anchos.reduce((a, b) => a + b, 0) }
}

/** Los módulos que ocupa un texto con las dos zonas de silencio. */
export const modulosConSilencio = (texto: string) => code128(texto).modulos + 2 * SILENCIO

/** Las barras como rectángulos, en módulos y ya corridas por la zona de silencio izquierda. */
export function rectangulosDe(b: Barras): { x: number; ancho: number }[] {
  const lista: { x: number; ancho: number }[] = []
  let x = SILENCIO
  b.anchos.forEach((ancho, i) => {
    if (i % 2 === 0) lista.push({ x, ancho })
    x += ancho
  })
  return lista
}
