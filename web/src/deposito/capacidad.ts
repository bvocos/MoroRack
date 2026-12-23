import { distribuir, type Rack } from './modulosRack'
export function medidaPositiva(texto: string) {
  const s = texto.trim().replace(',', '.')
  const valor = Number(s)
  return /^[+]?(?:\d+\.?\d*|\.\d+)(?:e[+-]?\d+)?$/i.test(s) && Number.isFinite(valor) && valor > 0 ? valor : null
}

// Evitar perder una caja cuando la división exacta cae apenas por debajo de un entero.
function enteras(disponible: number, medida: number) {
  const n = disponible / medida
  return Math.floor(n + n * Number.EPSILON * 2)
}

export function capacidad(e: Rack & { profundidad: number }, ancho: string, fondo: string, altura = '', nivel = 1, posicion = 1) {
  const { niveles, avisos } = distribuir(e)
  if (avisos.length) return { error: 'Corregí la distribución para calcular la capacidad.' }
  const seleccionado = niveles[nivel - 1] ?? niveles[0]!
  const celda = seleccionado.espacios[posicion - 1] ?? seleccionado.espacios[0]!
  const anchoPosicion = celda.anchoCm
  if (![ancho, fondo, altura].some(s => s.trim())) return { anchoPosicion }
  const frente = medidaPositiva(ancho)
  const profundidad = fondo.trim() ? medidaPositiva(fondo) : null
  const alto = altura.trim() ? medidaPositiva(altura) : null
  if (!frente || (fondo.trim() && !profundidad) || (altura.trim() && !alto))
    return { anchoPosicion, error: 'Ingresá el ancho y medidas positivas en cm.' }
  const filas = profundidad === null ? 1 : enteras(e.profundidad * 100, profundidad)
  const porFrente = (c: typeof celda) => alto && alto > c.alturaCm ? 0 : enteras(c.anchoCm, frente)
  const porNivel = (n: typeof seleccionado) => n.espacios.reduce((s,c) => s + porFrente(c) * filas, 0)
  const total = niveles.reduce((s,n) => s + porNivel(n), 0)
  if (!Number.isSafeInteger(total)) return { anchoPosicion, error: 'La cantidad supera la precisión de la calculadora.' }
  if (alto && niveles.every(n => n.espacios.every(c => alto > c.alturaCm)))
    return { anchoPosicion, error: 'La caja supera la altura útil. Entran 0 unidades.' }
  const porFila = porFrente(celda)
  return { anchoPosicion, resultado: { porFila, filas, posicion: porFila * filas, nivel: porNivel(seleccionado), total } }
}
