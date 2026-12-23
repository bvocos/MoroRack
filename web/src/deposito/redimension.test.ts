import { expect, it } from 'vitest'
import { aPlano, estructuraDe } from './escena'
import { crearMueble } from './mobiliario'
import { type Documento, type Estanteria } from './modelo'
import { anclas, centro, opuesta, prepararTamano, type Ancla } from './redimension'

const izquierda: Ancla = { x: -1, y: 0 }
const arriba: Ancla = { x: -1, y: -1 }
const rack = { ...crearMueble('Rack', { id: 'a', pasillo: 1, numero: 1, x: 5, y: 5, sectorId: null }), ancho: 2, profundidad: 1 }
function plano(...estanterias: Estanteria[]): Documento {
  return { plano: { nombre: 'Prueba', ancho: 10, largo: 10, alto: 4, croquisX: 0, croquisY: 0, croquisEscala: 1, croquisOpacidad: 1 },
    estanterias, sectores: [], zonas: [] }
}
const punto = (e: Estanteria, a: Ancla) => aPlano(e, a.x * e.ancho / 2, a.y * e.profundidad / 2)

for (const rotacion of [0, 90, 37.25]) {
  for (const a of anclas.filter(a => a.x || a.y)) {
    it(`mantiene fijo el opuesto al control (${a.x},${a.y}) a ${rotacion}°`, () => {
      const e = { ...rack, rotacion }
      const fija = opuesta(a)
      const delta = aPlano({ x: 0, y: 0, rotacion }, a.x, a.y)
      const { pieza } = prepararTamano(plano(e), e, fija).arrastrar(delta, false)
      expect(pieza.ancho).toBe(2 + Math.abs(a.x))
      expect(pieza.profundidad).toBe(1 + Math.abs(a.y))
      expect(punto(pieza,fija).x).toBeCloseTo(punto(e,fija).x, 12)
      expect(punto(pieza,fija).y).toBeCloseTo(punto(e,fija).y, 12)
      expect(pieza.alto).toBe(e.alto)
    })
  }
}

it('permite ampliar desde la pared y rechaza la edición simétrica inválida', () => {
  const e = { ...rack, x: 1 }
  const d = plano(e)
  const fijo = prepararTamano(d,e,izquierda)
  expect(fijo.numerica('ancho',5).pieza.x).toBe(2.5)
  expect(fijo.numerica('ancho',12).error).toContain('10 m')
  expect(prepararTamano(d,e,centro).numerica('ancho',4).pieza).toBe(e)
  expect(fijo.arrastrar({ x: 7.93, y: 0 },true).pieza.ancho).toBe(10)
  expect(fijo.arrastrar({ x: 7.93, y: 0 },false).pieza.ancho).toBe(9.93)
})

it('un salto contra un mueble girado detiene sólo el eje ocupado', () => {
  const otro = { ...rack, id: 'b', numero: 2, rotacion: 90, x: 7.5 }
  const s = prepararTamano(plano(rack,otro), rack, arriba)
  const r = s.arrastrar({ x: 30, y: 3 },false)
  expect(r.pieza).toMatchObject({ ancho: 3, profundidad: 4 })
  expect(r.limite).toContain('P01-E02')
  expect(s.numerica('ancho',3).error).toBeNull()
  expect(s.numerica('ancho',3.001).error).toContain('P01-E02')
  expect(otro.x).toBe(7.5)
})

it('respeta un entrante delgado y una exclusión dentro de la huella', () => {
  const d = plano(rack)
  const p = (x: number, y: number) => ({ x, y })
  d.plano.exclusiones = [[p(7,4.8),p(7.1,4.8),p(7.1,5.2),p(7,5.2)]]
  expect(prepararTamano(d,rack,izquierda).arrastrar(p(99,0),false).pieza.ancho).toBe(3)
  d.plano.exclusiones = []
  d.plano.contorno = [p(0,0),p(7,0),p(7,5.2),p(7.1,5.2),p(7.1,0),p(10,0),p(10,10),p(0,10)]
  expect(prepararTamano(d,rack,izquierda).arrastrar(p(99,0),true).pieza.ancho).toBe(3)
})

for (const tipo of ['Rack','Mesa','Modular','Cajones'] as const) {
  it('reduce sin tocar la configuración de ' + tipo, () => {
    const e = crearMueble(tipo,rack)
    if (tipo !== 'Mesa') e.distribucion = { largoEspacioM: 1.91, ajustes: [{ nivel: 1, posicion: 1, anchoUtilCm: 17, alturaUtilCm: 22 }] }
    const copia = structuredClone(e)
    const { pieza } = prepararTamano(plano(e),e,izquierda).arrastrar({ x: -0.3, y: 2 },false)
    expect(pieza.ancho).toBeCloseTo(e.ancho - 0.3)
    expect(pieza).toEqual({ ...copia, x: pieza.x, ancho: pieza.ancho })
    expect(e).toEqual(copia)
    if (tipo === 'Rack') expect(estructuraDe(pieza).tablas[0]).toMatchObject({ x: pieza.x, y: pieza.y, ancho: pieza.ancho, profundidad: pieza.profundidad })
  })
}
