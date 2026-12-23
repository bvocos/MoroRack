import { minimoFondo } from './acceso'
import { aPlano } from './escena'
import { ajustar, codigoEstanteria, rectanguloDe, penetracion, type Documento, type Estanteria, type Punto } from './modelo'
import { EPS, perimetro, preparar, type Huella } from './perimetro'
import { AJUSTE_METROS } from './movimiento'

export type Ancla = { x: -1 | 0 | 1; y: -1 | 0 | 1 }
export const centro: Ancla = { x: 0, y: 0 }
export const anclas = ([-1, 0, 1] as const).flatMap(y => ([-1, 0, 1] as const).map(x => ({ x, y })))
export const opuesta = (a: Ancla) => anclas.find(p => p.x === -a.x && p.y === -a.y)!
export const nombreAncla = (a: Ancla) => [
  'Superior izquierda', 'Superior central', 'Superior derecha',
  'Central izquierda', 'Centro', 'Central derecha',
  'Inferior izquierda', 'Inferior central', 'Inferior derecha',
][(a.y + 1) * 3 + a.x + 1]!
export function cursor(a: Ancla, giro: number) {
  const grados = Math.atan2(a.y, a.x) * 180 / Math.PI + giro
  return ['ew', 'nwse', 'ns', 'nesw'][(Math.round(grados / 45) % 4 + 4) % 4] + '-resize'
}

export type Dimension = 'ancho' | 'profundidad'
export type PreviaTamano = { pieza: Estanteria; fija: Ancla; limite: string | null }
export const MAXIMO = 50
const PASO = 0.01
export function anclada<T extends Huella>(e: T, a: Ancla, ancho: number, profundidad: number): T {
  const posicion = aPlano(e, a.x * (e.ancho - ancho) / 2, a.y * (e.profundidad - profundidad) / 2)
  return { ...e, ...posicion, ancho, profundidad }
}

export function prepararTamano(d: Documento, original: Estanteria, fija: Ancla) {
  const planta = perimetro(d.plano)
  const reserva = minimoFondo(original) / 100
  const otros = d.estanterias.filter(e => e.id !== original.id).map(e => ({
    margen: penetracion(rectanguloDe(original),rectanguloDe(e)), caja: rectanguloDe(e), radio: Math.hypot(e.ancho, e.profundidad) / 2, codigo: codigoEstanteria(e),
  }))
  const crear = (w: number, h: number) => anclada(original, fija, w, h)
  function obstaculo(e: Estanteria) {
    if (!preparar(planta, e).valida(e)) return 'Pared o área excluida'
    const caja = rectanguloDe(e)
    const r = Math.hypot(e.ancho, e.profundidad) / 2
    for (const otro of otros) {
      if (Math.abs(e.x - otro.caja.x) > r + otro.radio || Math.abs(e.y - otro.caja.y) > r + otro.radio) continue
      if (penetracion(caja, otro.caja) > otro.margen + EPS) return 'Mueble ' + otro.codigo
    }
    return null
  }

  // Con ancla fija y medidas crecientes, cada huella contiene la anterior.
  // Por eso la primera colisión no puede atravesarse ni con un salto del puntero.
  function hasta(desde: Estanteria, fin: Estanteria) {
    if (!obstaculo(fin)) return fin
    let inferior = 0, superior = 1, mejor = desde
    for (let i = 0; i < 40; i++) {
      const t = (inferior + superior) / 2
      const prueba = crear(desde.ancho + (fin.ancho - desde.ancho) * t,
        desde.profundidad + (fin.profundidad - desde.profundidad) * t)
      if (obstaculo(prueba)) superior = t
      else { inferior = t; mejor = prueba }
    }
    // Evitar que la tolerancia del SAT se acumule en ediciones sucesivas.
    const limpiar = (v: number, base: number) => v === base ? v : Math.max(base, +v.toFixed(8))
    const exacta = crear(limpiar(mejor.ancho, desde.ancho), limpiar(mejor.profundidad, desde.profundidad))
    return obstaculo(exacta) ? mejor : exacta
  }
  const conMedida = (e: Estanteria, k: Dimension, v: number) =>
    crear(k === 'ancho' ? v : e.ancho, k === 'profundidad' ? v : e.profundidad)

  function numerica(k: Dimension, v: number) {
    if (k === 'profundidad' && v * (1 + 1e-12) < reserva)
      return { pieza: original, error: 'Las caras requieren al menos ' + reserva.toLocaleString('es-AR', { maximumFractionDigits: 6 }) + ' m de profundidad.' }
    const pieza = conMedida(original, k, v)
    const causa = obstaculo(pieza)
    if (!causa) return { pieza, error: null }
    const max = v > original[k] && !obstaculo(original) ? hasta(original, pieza)[k] : null
    const primero = max == null ? null : obstaculo(conMedida(original, k, max + 10 * EPS))
    const metros = max == null ? '' : ' Máximo con este anclaje ≈ ' + max.toLocaleString('es-AR', { maximumFractionDigits: 6 }) + ' m.'
    return { pieza: original, error: (primero ?? causa) + '.' + metros }
  }

  function arrastrar(delta: Punto, iman: boolean): PreviaTamano {
    const local = aPlano({ x: 0, y: 0, rotacion: -original.rotacion }, delta.x, delta.y)
    const medida = (base: number, delta: number) => {
      const paso = ajustar(delta, PASO)
      return paso ? +(base + paso).toFixed(12) : base
    }
    const w = medida(original.ancho, -fija.x * local.x)
    const h = medida(original.profundidad, -fija.y * local.y)
    const acotar = (v: number, base: number) => Math.min(MAXIMO, Math.max(Math.min(PASO, base), v))
    const fin = crear(acotar(w, original.ancho), Math.max(Math.min(reserva, original.profundidad), acotar(h, original.profundidad)))
    // Reducir primero. La expansión posterior es monótona incluso en gestos mixtos.
    const inicio = crear(Math.min(original.ancho, fin.ancho), Math.min(original.profundidad, fin.profundidad))
    const causa = obstaculo(inicio)
    if (causa) return { pieza: original, fija, limite: causa }
    let limite = obstaculo(fin)
    let pieza = limite ? hasta(inicio, fin) : fin
    for (const k of ['ancho', 'profundidad'] as const) {
      // Si una esquina llega a un obstáculo, agotar el recorrido del eje libre.
      if (fin[k] > pieza[k] + EPS) pieza = hasta(pieza, conMedida(pieza, k, fin[k]))
      if (iman && pieza[k] > original[k] && fin[k] - pieza[k] < EPS) {
        const cerca = conMedida(pieza, k, Math.min(MAXIMO, pieza[k] + AJUSTE_METROS))
        if (!preparar(planta, cerca).valida(cerca)) {
          const contacto = hasta(pieza, cerca)
          // El imán sólo atrae paredes. Un mueble intermedio bloquea la atracción.
          const mas = conMedida(contacto, k, contacto[k] + 10 * EPS)
          if (!preparar(planta, mas).valida(mas)) {
            pieza = contacto
            limite ??= 'Ajuste a pared'
          }
        }
      }
    }
    // El destino puede quedar más allá de varias barreras. Informar el contacto efectivo.
    for (const k of ['ancho', 'profundidad'] as const) {
      if (fin[k] > pieza[k] + EPS) {
        limite = obstaculo(conMedida(pieza, k, pieza[k] + 10 * EPS)) ?? limite
        break
      }
    }
    if (h < reserva) limite ??= 'Fondo asignado a las caras'
    if (fin.ancho !== w || fin.profundidad !== h) limite ??= 'Límite de medida'
    return { pieza, fija, limite }
  }

  return { numerica, arrastrar }
}
