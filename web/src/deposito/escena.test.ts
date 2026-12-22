import { describe, expect, it } from 'vitest'
import { Object3D, Vector3 } from 'three'
import { aPlano, armarEscena, buscar, estructuraDe, frente, giroTres, ubicaciones3D, vistaDePasillo } from './escena'
import { planoEjemplo } from './ejemplo'
import type { Estanteria } from './modelo'

const estanteria = (rotacion: number, cambios: Partial<Estanteria> = {}): Estanteria => ({
  id: 'e', pasillo: 2, numero: 3, x: 10, y: 6, rotacion, ancho: 2, profundidad: 0.6, alto: 2, niveles: 4, posicionesPorNivel: 2, sectorId: null, ...cambios,
})

const producto = (a: { x: number; y: number }, b: { x: number; y: number }) => a.x * b.x + a.y * b.y

describe('el frente queda del mismo lado en 2D y en 3D', () => {
  for (const giro of [0, 90, 180, 270]) {
    it(`girada ${giro}°`, () => {
      const e = estanteria(giro)
      // 2D: la línea gruesa es el borde +Y local; su punto medio, visto desde el centro, es la dirección del frente.
      const linea = aPlano(e, 0, e.profundidad / 2)
      const haciaLaLinea = { x: (linea.x - e.x) / (e.profundidad / 2), y: (linea.y - e.y) / (e.profundidad / 2) }
      expect(haciaLaLinea.x).toBeCloseTo(frente(giro).x)
      expect(haciaLaLinea.y).toBeCloseTo(frente(giro).y)

      // 3D: una pieza de Three.js con el giro convertido manda su +Z local (el frente) al mismo lado del plano.
      const pieza = new Object3D()
      pieza.rotation.y = giroTres(giro)
      pieza.updateMatrixWorld()
      const z = new Vector3(0, 0, 1).applyMatrix4(pieza.matrixWorld)
      expect(z.x).toBeCloseTo(frente(giro).x)
      expect(z.z).toBeCloseTo(frente(giro).y)

      // Las cajas van corridas hacia el frente, el fondo hacia atrás y la franja del piso adelante.
      const centro = { x: e.x, y: e.y }
      const hacia = (p: { x: number; y: number }) => producto({ x: p.x - centro.x, y: p.y - centro.y }, frente(giro))
      for (const u of ubicaciones3D(e)) expect(hacia(u)).toBeGreaterThan(0)
      const { fondo, frente: franja } = estructuraDe(e)
      expect(hacia(fondo)).toBeLessThan(0)
      expect(hacia(franja)).toBeGreaterThan(e.profundidad / 2)
    })
  }
  it('giro 0: el frente mira hacia abajo del plano (+Y), como en el 2D', () => {
    expect(frente(0)).toEqual({ x: 0, y: 1 })
    expect(frente(90)).toEqual({ x: -1, y: 0 })
  })
})

describe('ubicaciones en 3D', () => {
  it('una caja por código, el nivel 1 abajo y las posiciones de izquierda a derecha mirando el frente', () => {
    const e = estanteria(0)
    const cajas = ubicaciones3D(e)
    expect(cajas.map((c) => c.codigo).slice(0, 3)).toEqual(['P02-E03-N01-C01', 'P02-E03-N01-C02', 'P02-E03-N02-C01'])
    expect(cajas).toHaveLength(8)
    expect(cajas[2]!.z).toBeGreaterThan(cajas[0]!.z)
    // Parado frente a la estantería (mirando hacia -Y), la izquierda es -X: la C01 queda a la izquierda.
    expect(cajas[0]!.x).toBeLessThan(cajas[1]!.x)
    for (const c of cajas) expect(c.z + c.alto / 2).toBeLessThanOrEqual(e.alto)
  })
  it('busca por ubicación, estantería o zona, sin distinguir mayúsculas', () => {
    let n = 0
    const d = planoEjemplo(() => `id-${n++}`)
    const escena = armarEscena(d)
    expect(escena.ubicaciones).toHaveLength(228)
    expect(buscar(d, escena, ' p02-e01-n03-c02 ')?.tipo).toBe('ubicacion')
    expect(buscar(d, escena, 'P01-E05')?.tipo).toBe('estanteria')
    expect(buscar(d, escena, 'cuarentena')?.tipo).toBe('zona')
    expect(buscar(d, escena, 'P09-E99-N01')).toBeNull()
  })
  it('la vista de pasillo mira a lo largo, desde afuera', () => {
    const fila = [estanteria(0, { x: 2 }), estanteria(0, { x: 4 }), estanteria(0, { x: 6 })]
    const v = vistaDePasillo(fila)!
    expect(v.ojo.x).toBeLessThan(2)
    expect(v.ojo.y).toBeCloseTo(6)
    expect(v.mira.x).toBeCloseTo(4)
  })
})
