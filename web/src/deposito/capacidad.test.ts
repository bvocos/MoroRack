import { expect, it } from 'vitest'
import { capacidad, medidaPositiva } from './capacidad'

it('acepta decimales positivos sin redondearlos a un mínimo', () => {
  for (const s of ['0,000034', '.000034', '3.4e-5']) expect(medidaPositiva(s)).toBe(0.000034)
  for (const s of ['', '0', '-1', 'Infinity', '1.2.3', '0xff']) expect(medidaPositiva(s)).toBeNull()
})

it('usa las medidas de cada nivel y comprueba el alto sin apilar', () => {
  const medida = { ...rack, anchoUtilCm: 0.09, alturaUtilCm: 0.022 }
  expect(capacidad(medida, '0,01', '', '0.022').resultado?.total).toBe(36)
  expect(capacidad(medida, '0,01', '', '0.0221').error).toContain('0 unidades')
  expect(capacidad({ ...rack, anchoUtilCm: 1200 }, '100', '').error).toBeTruthy()
})

const rack = { alto: 2, ancho: 10.14, profundidad: 1.2, niveles: 4, posicionesPorNivel: 3 }

it('divide el frente y cuenta filas completas por posición', () => {
  expect(capacidad(rack, '30', '40', '')).toEqual({
    anchoPosicion: 338, resultado: { porFila: 11, filas: 3, posicion: 33, nivel: 99, total: 396 }
  })
})

it('respeta el ancho libre y no comparte sobrantes entre posiciones', () => {
  expect(capacidad({ ...rack, anchoUtilCm: 100 }, '30', '').resultado?.total).toBe(12)
  expect(capacidad({ ...rack, anchoUtilCm: 100 }, '34', '').resultado?.total).toBe(0)
  expect(capacidad(rack, '10', '120,1', '').resultado?.total).toBe(0)
})

it('acepta coma decimal y ajuste exacto', () => {
  expect(capacidad(rack, '33,8', '', '').resultado?.porFila).toBe(10)
})

it('rechaza medidas inválidas', () => {
  expect(capacidad(rack, '0', '', '').error).toBeTruthy()
  expect(capacidad(rack, '10', '', '-1').error).toBeTruthy()
  expect(capacidad(rack, '10', '-5', '').error).toBeTruthy()
})
