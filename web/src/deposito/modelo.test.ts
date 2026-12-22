import { describe, expect, it } from 'vitest'
import { Historial } from './historial'
import { planoEjemplo } from './ejemplo'
import { medidasLimitadas, tipoDeSalida } from './imagen'
import {
  ajustar, avisos, calibrar, codigoUbicacion, esquinas, fila, fueraDelPlano, normalizarGiro, numeroLibre, seSuperponen,
  type Documento, type Estanteria,
} from './modelo'

const estanteria = (cambios: Partial<Estanteria> = {}): Estanteria => ({
  id: 'e1', pasillo: 1, numero: 1, x: 5, y: 5, rotacion: 0, ancho: 2, profundidad: 0.5, alto: 2, niveles: 4, posicionesPorNivel: 1, sectorId: null, ...cambios,
})

const documento = (estanterias: Estanteria[]): Documento => ({
  plano: { nombre: 'P', ancho: 10, largo: 10, alto: 4, croquisEscala: 0.01, croquisX: 0, croquisY: 0, croquisOpacidad: 0.5 },
  sectores: [], zonas: [], estanterias,
})

describe('códigos', () => {
  it('nivel y, si hay más de una posición, columna', () => {
    expect(codigoUbicacion({ pasillo: 2, numero: 3, posicionesPorNivel: 1 }, 2, 1)).toBe('P02-E03-N02')
    expect(codigoUbicacion({ pasillo: 2, numero: 3, posicionesPorNivel: 4 }, 2, 1)).toBe('P02-E03-N02-C01')
  })
})

describe('escala', () => {
  it('con dos puntos y la distancia real, el croquis toma esa medida y el primer punto no se mueve', () => {
    // Con 0,01 m por píxel, los puntos están a 2 m (200 px). En la realidad son 5 m: 0,025 m por píxel.
    const nuevo = calibrar({ x: 1, y: 1, escala: 0.01 }, { x: 3, y: 1 }, { x: 3, y: 3 }, 5)
    expect(nuevo.escala).toBeCloseTo(0.025)
    // El primer punto era el píxel (200, 0): sigue en (3, 1).
    expect(nuevo.x + 200 * nuevo.escala).toBeCloseTo(3)
    expect(nuevo.y + 0 * nuevo.escala).toBeCloseTo(1)
  })
  it('rechaza dos puntos iguales o una distancia en cero', () => {
    expect(() => calibrar({ x: 0, y: 0, escala: 0.01 }, { x: 1, y: 1 }, { x: 1, y: 1 }, 3)).toThrow()
    expect(() => calibrar({ x: 0, y: 0, escala: 0.01 }, { x: 1, y: 1 }, { x: 2, y: 1 }, 0)).toThrow()
  })
  it('la grilla de 10 cm no deja errores de coma flotante', () => {
    expect(ajustar(1.2345)).toBe(1.2)
    expect(ajustar(0.1 + 0.2)).toBe(0.3)
    expect(ajustar(-0.06)).toBe(-0.1)
  })
})

describe('giro', () => {
  it('normaliza entre 0 y 360', () => {
    expect(normalizarGiro(-90)).toBe(270)
    expect(normalizarGiro(450)).toBe(90)
  })
  it('las esquinas giran sobre el centro', () => {
    const [a, b] = esquinas({ x: 0, y: 0, ancho: 2, largo: 1, rotacion: 90 })
    expect(a!.x).toBeCloseTo(0.5)
    expect(a!.y).toBeCloseTo(-1)
    expect(b!.x).toBeCloseTo(0.5)
    expect(b!.y).toBeCloseTo(1)
  })
  it('girada 90°, una estantería larga sale del plano aunque su centro esté adentro', () => {
    const e = { x: 1, y: 5, ancho: 4, largo: 0.5, rotacion: 0 }
    expect(fueraDelPlano(e, { ancho: 10, largo: 10 })).toBe(true)
    expect(fueraDelPlano({ ...e, rotacion: 90 }, { ancho: 10, largo: 10 })).toBe(false)
  })
})

describe('superposición', () => {
  it('detecta las que se pisan y deja pasar las que se tocan por un borde', () => {
    const a = { x: 0, y: 0, ancho: 2, largo: 0.5, rotacion: 0 }
    expect(seSuperponen(a, { ...a, x: 1 })).toBe(true)
    expect(seSuperponen(a, { ...a, x: 2 })).toBe(false)
    expect(seSuperponen(a, { ...a, y: 0.5 })).toBe(false)
  })
  it('tiene en cuenta el giro', () => {
    const a = { x: 0, y: 0, ancho: 2, largo: 0.2, rotacion: 0 }
    // Una cruz se pisa; la misma pieza al costado, girada, no.
    expect(seSuperponen(a, { ...a, rotacion: 90 })).toBe(true)
    expect(seSuperponen(a, { ...a, x: 1.5, y: 1.2, rotacion: 90 })).toBe(false)
  })
  it('avisa superposiciones y piezas fuera del plano, y marca los códigos repetidos', () => {
    const lista = avisos(documento([
      estanteria(), estanteria({ id: 'e2', numero: 2, x: 5.5 }), estanteria({ id: 'e3', numero: 2, x: 9.5 }),
    ]))
    expect(lista.map((a) => a.tipo).sort()).toEqual(['fuera', 'repetido', 'superpuestas'])
    expect(lista.find((a) => a.tipo === 'repetido')?.ids).toEqual(['e2', 'e3'])
  })
  it('el plano de ejemplo no tiene problemas', () => {
    let n = 0
    expect(avisos(planoEjemplo(() => `id-${n++}`))).toEqual([])
  })
})

describe('numeración', () => {
  it('una fila sigue los números y avanza sobre el frente, también girada', () => {
    let n = 0
    const base = estanteria({ numero: 4, rotacion: 90 })
    const nuevas = fila(base, 3, 0.1, () => `n${n++}`)
    expect(nuevas.map((e) => e.numero)).toEqual([5, 6])
    expect(nuevas.map((e) => e.id)).toEqual(['n0', 'n1'])
    // Girada 90°, el frente apunta hacia abajo: avanza en Y de a 2,1 m.
    expect(nuevas[0]!.x).toBeCloseTo(5)
    expect(nuevas[0]!.y).toBeCloseTo(7.1)
    expect(nuevas[1]!.y).toBeCloseTo(9.2)
  })
  it('el número libre saltea los usados del mismo pasillo', () => {
    const lista = [estanteria({ numero: 1 }), estanteria({ numero: 2 }), estanteria({ pasillo: 2, numero: 3 })]
    expect(numeroLibre(lista, 1)).toBe(3)
    expect(numeroLibre(lista, 2)).toBe(1)
  })
})

describe('deshacer', () => {
  it('deshace y rehace en orden, y un cambio nuevo borra lo que se podía rehacer', () => {
    const h = new Historial<{ n: number }>()
    let estado = { n: 1 }
    const cambiar = (n: number) => { h.registrar(estado); estado = { n } }
    cambiar(2)
    cambiar(3)
    estado = h.deshacer(estado)!
    expect(estado.n).toBe(2)
    estado = h.rehacer(estado)!
    expect(estado.n).toBe(3)
    estado = h.deshacer(estado)!
    cambiar(9)
    expect(h.puedeRehacer).toBe(false)
    estado = h.deshacer(estado)!
    estado = h.deshacer(estado)!
    expect(estado.n).toBe(1)
    expect(h.deshacer(estado)).toBeNull()
  })
  it('no guarda más que el límite', () => {
    const h = new Historial<number>(3)
    for (let i = 0; i < 10; i++) h.registrar(i)
    let estado = 10
    let pasos = 0
    while (h.puedeDeshacer) { estado = h.deshacer(estado)!; pasos++ }
    expect(pasos).toBe(3)
    expect(estado).toBe(7)
  })
})

describe('croquis', () => {
  it('limita el lado mayor a 4000 px sin deformar', () => {
    expect(medidasLimitadas(3000, 2000)).toEqual({ ancho: 3000, alto: 2000 })
    expect(medidasLimitadas(3024, 4032)).toEqual({ ancho: 3000, alto: 4000 })
    expect(medidasLimitadas(8000, 1000)).toEqual({ ancho: 4000, alto: 500 })
  })
  it('un PNG sigue siendo PNG; una foto sale como JPG', () => {
    expect(tipoDeSalida('image/png')).toBe('image/png')
    expect(tipoDeSalida('image/webp')).toBe('image/webp')
    expect(tipoDeSalida('image/jpeg')).toBe('image/jpeg')
    expect(tipoDeSalida('image/heic')).toBe('image/jpeg')
  })
  it('después de cambiar la imagen, deshacer no le pone la escala de la anterior y no se pierde el historial', () => {
    const h = new Historial<Documento>()
    let d = documento([estanteria()])
    const cambiar = (f: (x: Documento) => void) => { h.registrar(d); d = JSON.parse(JSON.stringify(d)); f(d) }
    cambiar((x) => { x.plano.croquisEscala = 0.03 }) // se fijó la escala de la imagen vieja
    cambiar((x) => { x.estanterias[0]!.x = 7 }) // se movió una estantería
    // Llega una imagen nueva con su escala: se corrige lo que se ve y todo el historial.
    const apoyo = { croquisEscala: 0.005, croquisX: 0, croquisY: 0 }
    Object.assign(d.plano, apoyo)
    h.ajustarTodos((x) => Object.assign(x.plano, apoyo))

    d = h.deshacer(d)!
    expect(d.estanterias[0]!.x).toBe(5)
    expect(d.plano.croquisEscala).toBe(0.005)
    d = h.deshacer(d)!
    expect(d.plano.croquisEscala).toBe(0.005)
    expect(h.puedeDeshacer).toBe(false)
    d = h.rehacer(d)!
    d = h.rehacer(d)!
    expect(d.estanterias[0]!.x).toBe(7)
    expect(d.plano.croquisEscala).toBe(0.005)
  })
})