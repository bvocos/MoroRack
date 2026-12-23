import type { Estanteria, Rectangulo, Punto } from './modelo'

/** Las cuatro esquinas, giradas sobre el centro. */
export function esquinas(r: Rectangulo): Punto[] {
  const a = (r.rotacion * Math.PI) / 180
  const [cos, sin] = [Math.cos(a), Math.sin(a)]
  const [mx, my] = [r.ancho / 2, r.largo / 2]
  return [[-mx, -my], [mx, -my], [mx, my], [-mx, my]].map(([dx, dy]) => ({ x: r.x + dx! * cos - dy! * sin, y: r.y + dx! * sin + dy! * cos }))
}

/** La estantería como rectángulo: el ancho es el frente y el largo, la profundidad. */
export const rectanguloDe = (e: Estanteria): Rectangulo => ({ x: e.x, y: e.y, ancho: e.ancho, largo: e.profundidad, rotacion: e.rotacion })

/**
 * Si dos rectángulos girados se pisan (ejes separadores). Tocarse por un borde no cuenta: dos estanterías pegadas lomo
 * con lomo están bien.
 */
export function seSuperponen(a: Rectangulo, b: Rectangulo, tolerancia = 0.005): boolean {
  return penetracion(a,b) > tolerancia
}

export function penetracion(a: Rectangulo, b: Rectangulo) {
  let minima = Infinity
  const pa = esquinas(a)
  const pb = esquinas(b)
  for (const poligono of [pa, pb]) {
    for (let i = 0; i < 4; i++) {
      const p1 = poligono[i]!
      const p2 = poligono[(i + 1) % 4]!
      const eje = { x: p2.y - p1.y, y: p1.x - p2.x }
      const largo = Math.hypot(eje.x, eje.y)
      const proyectar = (ps: Punto[]) => ps.map((p) => (p.x * eje.x + p.y * eje.y) / largo)
      const [ra, rb] = [proyectar(pa), proyectar(pb)]
      minima = Math.min(minima, Math.max(...ra)-Math.min(...rb), Math.max(...rb)-Math.min(...ra))
      if (minima <= 0) return 0
    }
  }
  return minima
}
