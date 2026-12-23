import type { Punto } from './modelo'
import { area, redondear } from './contorno'

export interface Figura {
  pagina: number
  puntos: Punto[]
  superficie?: number
}

// Los planos pueden tener márgenes y escalas de impresión diferentes.
// El área rotulada calibra ambos ejes con un único factor.
export function escalar(puntos: Punto[], metrosCuadrados: number) {
  const superficie = Math.abs(area(puntos))
  if (!superficie || !Number.isFinite(metrosCuadrados) || metrosCuadrados <= 0) return []
  const factor = Math.sqrt(metrosCuadrados / superficie)
  const izquierda = Math.min(...puntos.map(p => p.x))
  const arriba = Math.min(...puntos.map(p => p.y))
  return puntos.map(p => ({
    x: redondear((p.x - izquierda) * factor),
    y: redondear((p.y - arriba) * factor),
  }))
}
