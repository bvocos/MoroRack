import { codigoEstanteria, codigoUbicacion, type Documento, type Estanteria, type Punto } from './modelo'

/**
 * La geometría de la vista 3D, sacada del mismo documento que dibuja el 2D: no se modela nada a mano. En el 3D, el X del
 * plano es X, el Y del plano es Z y la altura es Y. Vale lo mismo que en el 2D: cada pieza se ubica por su centro y su
 * giro, y el frente de una estantería es su lado +Y local (la línea gruesa del 2D).
 */

/** El giro del plano (horario visto desde arriba, con Y hacia abajo) como rotación de Three.js alrededor de Y. */
export const giroTres = (grados: number) => (-grados * Math.PI) / 180

/** Hacia dónde mira el frente, en el plano. Es la normal de la línea gruesa del 2D. */
export function frente(grados: number): Punto {
  const a = (grados * Math.PI) / 180
  return { x: limpio(-Math.sin(a)), y: limpio(Math.cos(a)) }
}

const limpio = (v: number) => (Math.abs(v) < 1e-12 ? 0 : v)

/** Un punto local de la pieza (dx sobre el frente, dy hacia el frente) en metros del plano. */
export function aPlano(p: { x: number; y: number; rotacion: number }, dx: number, dy: number): Punto {
  const a = (p.rotacion * Math.PI) / 180
  const [cos, sin] = [Math.cos(a), Math.sin(a)]
  return { x: p.x + dx * cos - dy * sin, y: p.y + dx * sin + dy * cos }
}

/** Grosor de tablas y parantes, en metros. */
export const TABLA = 0.03
export const PARANTE = 0.05

export interface Caja {
  /** Centro en metros: x e y del plano, z = altura. */
  x: number
  y: number
  z: number
  ancho: number
  profundidad: number
  alto: number
  rotacion: number
}

export interface Ubicacion3D extends Caja {
  codigo: string
  estanteriaId: string
  nivel: number
  posicion: number
}

/** Alto de cada nivel: el 1 es el de abajo y apoya en el piso. */
export const altoDeNivel = (e: Estanteria) => e.alto / e.niveles

/** Las ubicaciones de una estantería como cajas, de abajo hacia arriba y de izquierda a derecha mirando el frente. */
export function ubicaciones3D(e: Estanteria): Ubicacion3D[] {
  const lista: Ubicacion3D[] = []
  const nivelAlto = altoDeNivel(e)
  const anchoPosicion = (e.ancho - PARANTE) / e.posicionesPorNivel
  for (let nivel = 1; nivel <= e.niveles; nivel++)
    for (let posicion = 1; posicion <= e.posicionesPorNivel; posicion++) {
      // Corridas hacia el frente: así se ve de qué lado se toman.
      const dx = -e.ancho / 2 + PARANTE / 2 + (posicion - 0.5) * anchoPosicion
      const dy = e.profundidad * 0.08
      const centro = aPlano(e, dx, dy)
      const alto = Math.max(nivelAlto * 0.62, 0.05)
      lista.push({
        codigo: codigoUbicacion(e, nivel, posicion), estanteriaId: e.id, nivel, posicion,
        x: centro.x, y: centro.y, z: (nivel - 1) * nivelAlto + TABLA + alto / 2,
        ancho: Math.max(anchoPosicion * 0.86, 0.04), profundidad: e.profundidad * 0.74, alto, rotacion: e.rotacion,
      })
    }
  return lista
}

/** Tablas (una por nivel y la de arriba), cuatro parantes y el fondo, que marca el lado de atrás. */
export function estructuraDe(e: Estanteria): { tablas: Caja[]; parantes: Caja[]; fondo: Caja; frente: Caja } {
  const nivelAlto = altoDeNivel(e)
  const tablas = Array.from({ length: e.niveles + 1 }, (_, i) => ({
    x: e.x, y: e.y, z: Math.min(i * nivelAlto, e.alto - TABLA / 2) + TABLA / 2, ancho: e.ancho, profundidad: e.profundidad, alto: TABLA, rotacion: e.rotacion,
  }))
  const parantes = [[-1, -1], [1, -1], [1, 1], [-1, 1]].map(([sx, sy]) => {
    const p = aPlano(e, sx! * (e.ancho / 2 - PARANTE / 2), sy! * (e.profundidad / 2 - PARANTE / 2))
    return { x: p.x, y: p.y, z: e.alto / 2, ancho: PARANTE, profundidad: PARANTE, alto: e.alto, rotacion: e.rotacion }
  })
  const atras = aPlano(e, 0, -e.profundidad / 2 + 0.01)
  const adelante = aPlano(e, 0, e.profundidad / 2 + 0.05)
  return {
    tablas, parantes,
    fondo: { x: atras.x, y: atras.y, z: e.alto / 2, ancho: e.ancho, profundidad: 0.02, alto: e.alto, rotacion: e.rotacion },
    // Una franja en el piso, del lado del frente: la misma línea gruesa del 2D.
    frente: { x: adelante.x, y: adelante.y, z: 0.006, ancho: e.ancho, profundidad: 0.1, alto: 0.012, rotacion: e.rotacion },
  }
}

export interface Escena {
  ubicaciones: Ubicacion3D[]
  porCodigo: Map<string, Ubicacion3D>
  estanteriasPorPasillo: Map<number, Estanteria[]>
}

export function armarEscena(d: Documento): Escena {
  const ubicaciones = d.estanterias.flatMap(ubicaciones3D)
  const porPasillo = new Map<number, Estanteria[]>()
  for (const e of d.estanterias) porPasillo.set(e.pasillo, [...(porPasillo.get(e.pasillo) ?? []), e])
  return { ubicaciones, porCodigo: new Map(ubicaciones.map((u) => [u.codigo, u])), estanteriasPorPasillo: porPasillo }
}

export type Encontrado =
  | { tipo: 'ubicacion'; ubicacion: Ubicacion3D }
  | { tipo: 'estanteria'; estanteria: Estanteria }
  | { tipo: 'zona'; zona: Documento['zonas'][number] }

/** Lo escrito o escaneado: una ubicación, una estantería (P01-E02) o una zona. Sin distinguir mayúsculas. */
export function buscar(d: Documento, escena: Escena, texto: string): Encontrado | null {
  const codigo = texto.trim().toUpperCase()
  if (!codigo) return null
  const ubicacion = escena.porCodigo.get(codigo)
  if (ubicacion) return { tipo: 'ubicacion', ubicacion }
  const estanteria = d.estanterias.find((e) => codigoEstanteria(e) === codigo)
  if (estanteria) return { tipo: 'estanteria', estanteria }
  const zona = d.zonas.find((z) => z.codigo.toUpperCase() === codigo)
  return zona ? { tipo: 'zona', zona } : null
}

/**
 * Desde dónde mirar un pasillo: parado en una punta, a la altura de los ojos, mirando a lo largo. El largo del pasillo
 * es el lado más largo de lo que ocupan sus estanterías.
 */
export function vistaDePasillo(estanterias: Estanteria[]): { ojo: { x: number; y: number; z: number }; mira: { x: number; y: number; z: number } } | null {
  if (!estanterias.length) return null
  const xs = estanterias.map((e) => e.x)
  const ys = estanterias.map((e) => e.y)
  const [minX, maxX, minY, maxY] = [Math.min(...xs), Math.max(...xs), Math.min(...ys), Math.max(...ys)]
  const centro = { x: (minX + maxX) / 2, y: (minY + maxY) / 2 }
  const alto = Math.max(...estanterias.map((e) => e.alto))
  const aLoLargoDeX = maxX - minX >= maxY - minY
  const largo = Math.max(aLoLargoDeX ? maxX - minX : maxY - minY, 2)
  const atras = largo / 2 + 3
  const ojo = aLoLargoDeX ? { x: centro.x - atras, y: centro.y } : { x: centro.x, y: centro.y + atras }
  return { ojo: { ...ojo, z: Math.min(1.7, alto + 0.5) }, mira: { ...centro, z: Math.min(1.1, alto / 2) } }
}
