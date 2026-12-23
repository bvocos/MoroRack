import { expect, it } from 'vitest'
import { accesoDe, asignar, errorAcceso, regionesDe } from './acceso'
import { capacidad } from './capacidad'
import { aPlano, armarEscena, ubicaciones3D } from './escena'
import { detalle, ETIQUETA_PRUEBA, filtrar } from './etiquetas'
import { Historial } from './historial'
import { copiarMueble, crearMueble } from './mobiliario'
import { ubicacionesDe, type Documento, type Estanteria } from './modelo'
import { partesDe } from './muebles3d'
import { prepararTamano } from './redimension'

const original = { ...crearMueble('Rack', { x: 4, y: 4, id: 'r', pasillo: 1, numero: 1, sectorId: null }),
  ancho: 2, profundidad: 1.2, niveles: 1, posicionesPorNivel: 1, mueble: null }
const doble: Estanteria = { ...original, mueble: { tipo: 'Rack', acceso: { pasilloB: 3, fondos: [] } } }
function repartido(frenteCm = 70, reversoCm = 40): Estanteria {
  return { ...doble, mueble: { tipo: 'Rack', acceso: asignar(doble, 1, 1, { frenteCm, reversoCm }) } }
}
const plano = (e: Estanteria): Documento => ({ plano: { nombre: 'Prueba', ancho: 10, largo: 10, alto: 4,
  croquisEscala: 1, croquisX: 0, croquisY: 0, croquisOpacidad: 1 }, sectores: [], zonas: [], estanterias: [e] })

it('un rack histórico comparte el código, la huella y la capacidad al habilitar B', () => {
  expect(accesoDe(original)).toBeFalsy()
  expect(ubicacionesDe(original)).toBe(1)
  expect(ubicacionesDe(doble)).toBe(1)
  expect(ubicaciones3D(doble)[0]).toMatchObject({ cara: 'AB', codigo: 'P01-E01-N01' })
  expect(capacidad(doble,'20','10').resultado).toEqual(capacidad(original,'20','10').resultado)
  expect(partesDe(doble)).toHaveLength(partesDe(original).length + 1)
})

it('70 y 40 dejan 10 cm libres y se calculan por separado', () => {
  const e = repartido()
  expect(errorAcceso(e)).toBeNull()
  const c = capacidad(e, '20', '20')
  expect(c.resultado?.total).toBe(50)
  expect(c.porCara).toEqual([{ cara:'A', cantidad:30 },{ cara:'B', cantidad:20 }])
  expect(capacidad(e,'20','').resultado?.total).toBe(10)
  expect(ubicacionesDe(e)).toBe(2)
  expect(errorAcceso(repartido(80,41))).toBeTruthy()
  expect(errorAcceso(repartido(-1,40))).toBeTruthy()
  expect(errorAcceso(repartido(0,0))).toBeTruthy()
})

it('una sola cara puede usar todo el fondo sin crear una segunda ubicación', () => {
  for (const e of [repartido(120,0), repartido(0,120)]) {
    expect(ubicacionesDe(e)).toBe(1)
    expect(ubicaciones3D(e)[0]?.codigo).toBe('P01-E01-N01')
    expect(capacidad(e,'20','20').resultado?.total).toBe(60)
  }
})

it('rotar conserva la identidad y lleva B al lado opuesto', () => {
  for (const rotacion of [0,90,213.25]) {
    const e = { ...repartido(), rotacion }
    const escena = armarEscena(plano(e))
    for (const [codigo, y] of [['P01-E01-N01',.25],['P01-E01-B01',-.4]] as const) {
      const p = aPlano(e,0,y)
      const caja = escena.porCodigo.get(codigo)!
      expect(caja.x).toBeCloseTo(p.x)
      expect(caja.y).toBeCloseTo(p.y)
      expect(caja.estanteriaId).toBe(original.id)
    }
  }
})

it('el historial y las copias conservan las asignaciones sin compartir referencias', () => {
  const e = repartido()
  const historial = new Historial<Estanteria>()
  historial.registrar(doble)
  expect(historial.deshacer(e)).toEqual(doble)
  expect(historial.rehacer(doble)).toEqual(e)
  expect(accesoDe(copiarMueble(e))?.fondos).not.toBe(accesoDe(e)?.fondos)
  const dos = { ...e, posicionesPorNivel: 2 }
  expect(asignar(dos,1,0,{ frenteCm: 10, reversoCm: 30 }).fondos).toHaveLength(2)
  expect(regionesDe(dos)(1,2)[0]?.cara).toBe('AB')
})

it('impide invadir el fondo asignado al redimensionar', () => {
  const e = repartido()
  const s = prepararTamano(plano(e),e,{ x:0, y:-1 })
  expect(s.numerica('profundidad',1).error).toBeTruthy()
  expect(s.arrastrar({ x:0, y:-1 },false).pieza.profundidad).toBeCloseTo(1.1)
})

it('una etiqueta compartida aparece en ambos pasillos y B sólo en su pasillo', () => {
  const base = { ...ETIQUETA_PRUEBA, id:'et', estanteriaId:'r', pasillo:1, pasilloB:3, cara:'AB' as const }
  const b = { ...base, id:'b', cara:'B' as const }
  const filtro = { alcance:'pasillo' as const, valor:'1', soloPendientes:false }
  expect(filtrar([base,b],filtro)).toEqual([base])
  expect(filtrar([base,b],{ ...filtro, valor:'3' })).toEqual([base,b])
  expect(detalle(b)).toContain('Cara B P3')
})
