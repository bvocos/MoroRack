import { describe, expect, it } from 'vitest'
import { Object3D, Vector3 } from 'three'
import {
  aPlano, armarEscena, buscar, DESDE_ARRIBA, direccionGeneral, ejesDeCamara, encuadre, estructuraDe, frente, giroTres, GROSOR_PARED, grillaDentro,
  paredesDe, puntosDelDeposito, ubicaciones3D, vistaDePasillo, type Punto3,
} from './escena'
import { contornoEmpire, planoEjemplo } from './ejemplo'
import { adentro } from './contorno'
import type { Estanteria } from './modelo'

it('dibuja los espacios útiles pequeños sin imponer el tamaño de la caja de ejemplo', () => {
  const rack = estanteria(0, { anchoUtilCm: 0.02, alturaUtilCm: 0.03 })
  const cajas = ubicaciones3D(rack)
  expect(cajas[0]!.alto).toBeCloseTo(0.0003, 8)
  expect(cajas[1]!.x - cajas[0]!.x).toBeCloseTo(0.0001, 8)
  expect(cajas[0]!.ancho).toBeLessThan(0.0001)
})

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
      expect(hacia(franja)).toBeGreaterThan(0)
      expect(hacia(franja) + franja.profundidad / 2).toBeCloseTo(e.profundidad / 2)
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
    expect(escena.ubicaciones).toHaveLength(150)
    expect(buscar(d, escena, ' p02-e01-n03-c02 ')?.tipo).toBe('ubicacion')
    expect(buscar(d, escena, 'P03-E05')?.tipo).toBe('estanteria')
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

describe('el depósito en 3D', () => {
  const forma = contornoEmpire()

  it('una pared por lado del contorno, sobre la línea y de punta a punta', () => {
    const paredes = paredesDe(forma)
    expect(paredes).toHaveLength(14)
    paredes.forEach((c, i) => {
      const [p, q] = [forma[i]!, forma[(i + 1) % forma.length]!]
      const extremo = aPlano(c, (c.ancho - GROSOR_PARED) / 2, 0)
      expect(extremo.x).toBeCloseTo(q.x, 6)
      expect(extremo.y).toBeCloseTo(q.y, 6)
      expect(aPlano(c, -(c.ancho - GROSOR_PARED) / 2, 0).x).toBeCloseTo(p.x, 6)
    })
  })

  it('la grilla del piso no pasa por la escalera ni por el patio', () => {
    const tramos = grillaDentro(forma)
    expect(tramos.length).toBeGreaterThan(20)
    for (const [x1, y1, x2, y2] of tramos) {
      for (const t of [0.1, 0.5, 0.9]) expect(adentro({ x: x1! + (x2! - x1!) * t, y: y1! + (y2! - y1!) * t }, forma)).toBe(true)
    }
    // La línea y = 5 cruza el patio: sólo queda el tramo del paso angosto.
    expect(tramos.filter((s) => s[1] === 5 && s[3] === 5)).toEqual([[5, 5, 5.95, 5]])
  })

  // Proyecta cada punto como lo haría la cámara y devuelve qué tan cerca del borde queda el más alejado (1 = en el borde).
  function ocupacion(puntos: Punto3[], ojo: Punto3, direccion: Punto3, fov: number, aspecto: number) {
    const { derecha, arriba, atras } = ejesDeCamara(direccion)
    const tanV = Math.tan((fov / 2) * Math.PI / 180)
    let maximo = 0
    for (const p of puntos) {
      const v = { x: p.x - ojo.x, y: p.y - ojo.y, z: p.z - ojo.z }
      const profundidad = -(v.x * atras.x + v.y * atras.y + v.z * atras.z)
      expect(profundidad).toBeGreaterThan(0)
      const x = (v.x * derecha.x + v.y * derecha.y + v.z * derecha.z) / (profundidad * tanV * aspecto)
      const y = (v.x * arriba.x + v.y * arriba.y + v.z * arriba.z) / (profundidad * tanV)
      maximo = Math.max(maximo, Math.abs(x), Math.abs(y))
    }
    return maximo
  }

  for (const [nombre, aspecto] of [['computadora', 1600 / 900], ['celular vertical', 390 / 844], ['tablet vertical', 820 / 1180]] as const) {
    it(`General y Desde arriba encuadran el depósito angosto y largo en ${nombre}`, () => {
      let n = 0
      const puntos = puntosDelDeposito(planoEjemplo(() => `id-${n++}`), forma)
      for (const direccion of [direccionGeneral(8.7, 20.1, aspecto), DESDE_ARRIBA]) {
        const { ojo } = encuadre(puntos, direccion, 50, aspecto)
        const ocupa = ocupacion(puntos, ojo, direccion, 50, aspecto)
        // Todo adentro, y sin achicarlo de más: el depósito llena la pantalla en un sentido.
        expect(ocupa).toBeLessThanOrEqual(1)
        expect(ocupa).toBeGreaterThan(0.85)
      }
    })
  }

  it('con la pantalla vertical, el lado largo se mira a lo largo; apaisada, de frente', () => {
    expect(Math.abs(direccionGeneral(8.7, 20.1, 0.46).y)).toBeGreaterThan(Math.abs(direccionGeneral(8.7, 20.1, 0.46).x))
    expect(Math.abs(direccionGeneral(8.7, 20.1, 1.8).x)).toBeGreaterThan(Math.abs(direccionGeneral(8.7, 20.1, 1.8).y))
  })
})
