import { expect, it } from 'vitest'
import { leerDxf, contornosDxf, calibrarDxf } from './dxf'
import { limites } from './contorno'
import { errorHuecos } from './perimetro'

function archivo(entidades: string, unidad = 4) {
  return leerDxf(('0 SECTION 2 HEADER 9 $INSUNITS 70 '+unidad+' 0 ENDSEC 0 SECTION 2 ENTITIES '+entidades+' 0 ENDSEC 0 EOF').split(' ').join('\r\n'))
}

it('une líneas invertidas y polilíneas por capa y conserva la posición de la exclusión', () => {
  const d = archivo('0 LINE 8 A 10 1000 20 0 11 9000 21 0 0 LWPOLYLINE 8 A 90 4 10 1000 20 0 10 1000 20 5000 10 9000 20 5000 10 9000 20 0 0 POLYLINE 8 B 70 1 0 VERTEX 10 2000 20 1000 0 VERTEX 10 3000 20 1000 0 VERTEX 10 3000 20 2000 0 VERTEX 10 2000 20 2000 0 SEQEND')
  expect(d.unidad).toEqual(['mm', .001])
  expect(contornosDxf(d.trazos,['A']).figuras).toHaveLength(1)
  const {figuras} = contornosDxf(d.trazos,d.capas)
  const p = calibrarDxf(figuras[0]!,figuras.slice(1),d.unidad![1])
  expect(limites(p.contorno)).toEqual({ancho:8,largo:5})
  expect(p.exclusiones[0]![0]).toEqual({x:1,y:4})
  expect(errorHuecos({...p,...limites(p.contorno)})).toBeFalsy()
})
it('avisa sobre curvas, trazos abiertos y unidades desconocidas', () => {
  const d = archivo('0 ARC 0 LINE 10 1 20 2 11 3 21 4 0 LWPOLYLINE 70 1 10 0 20 0 42 1 10 1 20 1',0)
  expect(d.unidad).toBeUndefined()
  expect(contornosDxf(d.trazos,d.capas)).toMatchObject({ abiertos:1, omitidos:['ARC','LWPOLYLINE'], figuras:[] })
})
it('calibra una polilínea cerrada y rechaza exclusiones fuera del perímetro', () => {
  const d = archivo('0 LWPOLYLINE 70 1 10 0 20 0 10 100 20 0 10 100 20 100 10 0 20 100')
  const {figuras} = contornosDxf(d.trazos,d.capas)
  const p = calibrarDxf(figuras[0]!,[figuras[0]!.map(q => ({...q,x:q.x+200}))],.1)
  expect(limites(p.contorno).ancho).toBe(10)
  expect(errorHuecos({...p,...limites(p.contorno)})).toBeTruthy()
})
it('rechaza archivos binarios o con pares truncados', () => {
  expect(() => leerDxf('AutoCAD Binary DXF')).toThrow()
  expect(() => leerDxf('0\nSECTION\n2')).toThrow()
})
