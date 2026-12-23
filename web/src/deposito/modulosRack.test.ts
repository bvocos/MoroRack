import { expect, it } from 'vitest'
import { distribuir, conAjuste } from './modulosRack'
import { capacidad } from './capacidad'
import { estructuraDe, ubicaciones3D } from './escena'
import { fila, type Estanteria } from './modelo'

const exterior = { ancho: 8.5, alto: 2, profundidad: 1.2 }
function rack(): Estanteria {
  return { ...exterior, id: 'a', x: 0, y: 0, rotacion: 0, niveles: 4, posicionesPorNivel: 3,
    pasillo: 1, numero: 1, sectorId: null }
}

it('mantiene 8,5 × 2 × 1,2 al pasar de 4 × 3 a 6 × 5, incluso con incompatibilidades', () => {
  const e = rack()
  e.distribucion = conAjuste(null, { nivel: 2, posicion: 1, anchoUtilCm: 0.001, alturaUtilCm: 0.002 })
  e.niveles = 6
  e.posicionesPorNivel = 5
  e.anchoUtilCm = 840
  e.alturaUtilCm = 40
  e.distribucion.largoEspacioM = 1.91
  const d = distribuir(e)
  expect(d.avisos.length).toBeGreaterThan(0)
  expect(d.niveles[1]!.espacios[0]).toMatchObject({ anchoCm: 0.001, alturaCm: 0.002 })
  const cajas = ubicaciones3D(e)
  expect(cajas).toHaveLength(30)
  const estructura = estructuraDe(e)
  for (const c of [...cajas, ...estructura.tablas, ...estructura.parantes, estructura.frente, estructura.fondo]) {
    expect(Math.abs(c.x) + c.ancho / 2).toBeLessThanOrEqual(4.25 + 1e-10)
    expect(Math.abs(c.y) + c.profundidad / 2).toBeLessThanOrEqual(0.6 + 1e-10)
    expect(c.z + c.alto / 2).toBeLessThanOrEqual(2 + 1e-10)
  }
  expect(e).toMatchObject(exterior)
  expect(JSON.parse(JSON.stringify(e))).toEqual(e)
})

it('reparte solo el espacio restante y calcula por celda con alturas distintas', () => {
  const e = rack()
  e.distribucion = conAjuste(null, { nivel: 1, posicion: 0, anchoUtilCm: 600, alturaUtilCm: 40 })
  e.distribucion = conAjuste(e.distribucion, { nivel: 1, posicion: 1, anchoUtilCm: 100, alturaUtilCm: 10 })
  expect(distribuir(e).niveles[0]!.espacios.map(p => p.anchoCm)).toEqual([100, 250, 250])
  expect(capacidad(e, '50', '', '20').resultado?.nivel).toBe(10)
  const copia = fila(e, 2, 0, () => 'b')[0]!
  expect(copia).toMatchObject(exterior)
  copia.distribucion!.ajustes[0]!.alturaUtilCm = 9
  expect(e.distribucion.ajustes[0]!.alturaUtilCm).toBe(40)
})

it('recupera medidas individuales al volver a agregar un nivel y una posición', () => {
  const e = rack()
  e.distribucion = conAjuste(null, { nivel: 4, posicion: 3, anchoUtilCm: 80, alturaUtilCm: 25 })
  e.posicionesPorNivel = 1
  e.niveles = 2
  expect(ubicaciones3D(e)).toHaveLength(2)
  const guardada = JSON.parse(JSON.stringify(e))
  guardada.posicionesPorNivel = 5
  guardada.niveles = 6
  expect(distribuir(guardada).niveles[3]!.espacios[2]).toMatchObject({ anchoCm: 80, alturaCm: 25 })
})

it('el largo por espacio puede cambiar sin variar el largo exterior', () => {
  const e = rack()
  e.distribucion = { largoEspacioM: 1.91, ajustes: [] }
  expect(distribuir(e).niveles[0]!.espacios[0]!.anchoCm).toBe(191)
  e.posicionesPorNivel = 5
  expect(distribuir(e).avisos.length).toBeGreaterThan(0)
  e.distribucion.largoEspacioM = 1.7
  expect(distribuir(e).avisos).toEqual([])
  expect(e).toMatchObject(exterior)
})
