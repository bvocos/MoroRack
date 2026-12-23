import { expect, it } from 'vitest'
import { area, limites } from './contorno'
import { planoEjemplo } from './ejemplo'
import { girarContorno, girarDocumento } from './giro'

it('gira la planta irregular con todas sus piezas y recupera el original', () => {
  let id = 0
  const doc = planoEjemplo(() => String(++id))
  const original = structuredClone(doc)
  girarDocumento(doc, 90)
  expect(doc.plano).toMatchObject({ ancho: 20.1, largo: 8.7 })
  expect(area(doc.plano.contorno!)).toBeCloseTo(area(original.plano.contorno!))
  for (const lista of ['sectores', 'zonas', 'estanterias'] as const) {
    original[lista].forEach((p, i) => {
      const q = doc[lista][i]!
      expect(q.x).toBeCloseTo(20.1 - p.y)
      expect(q.y).toBe(p.x)
      expect(q.rotacion).toBe((p.rotacion + 90) % 360)
    })
  }
  girarDocumento(doc, -90)
  expect(doc).toEqual(original)
})

it('conserva la escala del PDF después de cuatro giros', () => {
  const puntos = [{ x: 0, y: 0 }, { x: 8.711, y: 1 }, { x: 1, y: 23.816 }]
  let actual = girarContorno(puntos, -90)
  expect(limites(actual)).toEqual({ ancho: 23.816, largo: 8.711 })
  for (let i = 0; i < 3; i++) actual = girarContorno(actual, -90)
  expect(actual).toEqual(puntos)
})

it('mantiene rectangular un plano sin contorno', () => {
  const doc = planoEjemplo(() => '1')
  doc.plano.contorno = null
  girarDocumento(doc, -90)
  expect(doc.plano).toMatchObject({ ancho: 20.1, largo: 8.7, contorno: null })
})
