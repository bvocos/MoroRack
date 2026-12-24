import { expect, it } from 'vitest'
import { almacena, catalogo, conCajones, copiarMueble, crearMueble, tipoDe, type TipoMueble } from './mobiliario'
import { ubicaciones3D } from './escena'
import { fila, ubicacionesDe } from './modelo'
import { partesDe, frenteCajon } from './muebles3d'
import { distribuir } from './modulosRack'

const crear = (tipo: TipoMueble) => crearMueble(tipo, { id: 'm', numero: 1, pasillo: 1, x: 0, y: 0, sectorId: null })

it('un registro histórico sigue generando las mismas ubicaciones que un rack', () => {
  const e = crear('Rack')
  const anteriores = ubicaciones3D(e)
  delete e.mueble
  expect(tipoDe(e)).toBe('Rack')
  expect(ubicaciones3D(e)).toEqual(anteriores)
})

for (const def of Object.values(catalogo)) {
  it(def.nombre + ' conserva sus dimensiones al copiar, girar y generar su geometría', () => {
    const e = crear(def.opciones.tipo)
    const { ancho, alto, profundidad } = e
    const partes = partesDe(e)
    expect(partes.length).toBeGreaterThan(0)
    for (const p of partes) {
      expect(Math.abs(p.x) + p.ancho / 2).toBeLessThanOrEqual(ancho / 2 + 1e-9)
      expect(Math.abs(p.y) + p.profundidad / 2).toBeLessThanOrEqual(profundidad / 2 + 1e-9)
      expect(p.z + p.alto / 2).toBeLessThanOrEqual(alto + 1e-9)
      expect(p.z - p.alto / 2).toBeGreaterThanOrEqual(-1e-9)
    }
    e.rotacion = 90
    const copia = fila(e, 2, 0, () => 'otro')[0]!
    expect(copia.mueble).not.toBe(e.mueble)
    expect(copia.mueble).toEqual(e.mueble)
    expect(partesDe(copia).every(p => p.rotacion === 90)).toBe(true)
    expect(e).toMatchObject({ ancho, alto, profundidad })
    expect(ubicaciones3D(e)).toHaveLength(ubicacionesDe(e))
  })
}

it('la mesa muestra opciones independientes sin ubicaciones aun si se recibe una cantidad incorrecta', () => {
  const e = crear('Mesa')
  const otra = copiarMueble(e)
  otra.mueble = { tipo: 'Mesa', colorSuperficie: '#00ff00', estanteInferior: false }
  expect(partesDe(otra)[0]!.color).toBe('#00ff00')
  const [tapa]=partesDe(otra)
  const linea=partesDe(otra).find(p=>p.color==='#f6f5ef')!
  expect(tapa!.z+tapa!.alto/2).toBeCloseTo(linea.z-linea.alto/2)
  expect(linea.z+linea.alto/2).toBeCloseTo(otra.alto)
  expect(partesDe(otra).length).toBe(partesDe(e).length - 1)
  otra.niveles = otra.posicionesPorNivel = 3
  expect(almacena(otra)).toBe(false)
  expect(ubicacionesDe(otra)).toBe(0)
  expect(ubicaciones3D(otra)).toEqual([])
})

it.each(['Modular', 'Cajones'] as const)('%s admite nichos diferentes en cada fila', tipo => {
  const m = crear(tipo)
  m.distribucion = { ajustes: [{ nivel: 2, posicion: 1, anchoUtilCm: 15, alturaUtilCm: 18 }] }
  const d = distribuir(m)
  expect(d.niveles[1]!.espacios[0]).toMatchObject({ anchoCm: 15, alturaCm: 18 })
  expect(d.niveles[0]!.espacios[0]!.anchoCm).not.toBe(15)
  expect(partesDe(m).length).toBeGreaterThan(m.niveles + m.posicionesPorNivel)
})

it('ocultar cajones solo cambia la representación', () => {
  const e = crear('Cajones')
  const cajas = ubicaciones3D(e)
  expect(conCajones(e)).toBe(true)
  expect(frenteCajon(e, cajas[0]!).length).toBeGreaterThan(0)
  e.mueble = { tipo: 'Cajones', mostrarCajones: false }
  expect(frenteCajon(e, cajas[0]!)).toEqual([])
  expect(ubicaciones3D(e).map(c => c.codigo)).toEqual(cajas.map(c => c.codigo))
})
