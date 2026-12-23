import { expect, it } from 'vitest'
import { tramosDe, avisosDe } from './modulosRack'
import { ubicacionesDe, type Estanteria } from './modelo'
import { ubicaciones3D, estructuraDe } from './escena'
import { capacidad } from './capacidad'
import { errorAcceso } from './acceso'

function ejemplo(): Estanteria {
  return { id:'rack', pasillo:1, numero:1, sectorId:null, x:4,y:3,rotacion:0,
    ancho:6,profundidad:1,alto:3,niveles:3,posicionesPorNivel:1,
    mueble:{tipo:'Rack',acceso:{pasilloB:2,fondos:[{nivel:1,posicion:102,frenteCm:40,reversoCm:60}]}},
    distribucion:{ajustes:[], tramos:[{}, {largoM:1.8,niveles:4,divisiones:{1:2},
      ajustes:[{nivel:1,posicion:0,alturaUtilCm:60}]},{niveles:2}]}}
}

it('mantiene tramos desiguales, posiciones estables y una estructura compartida',()=>{
  const e=ejemplo()
  const ts=tramosDe(e)
  expect(ts.map(t=>t.ancho)).toEqual([2.1,1.8,2.1])
  expect(ts.map(t=>t.niveles.length)).toEqual([3,4,2])
  expect(ts.map(t=>t.niveles[0]!.alturaCm)).toEqual([100,60,150])
  expect(errorAcceso(e)).toBeNull()
  const lugares=ubicaciones3D(e)
  expect(lugares).toHaveLength(11)
  expect(ubicacionesDe(e)).toBe(lugares.length)
  expect(lugares.map(u=>u.codigo)).toEqual(expect.arrayContaining(['P01-E01-N01','P01-E01-T02-B01-C02']))
  expect(estructuraDe(e).parantes).toHaveLength(8)
  expect(estructuraDe(e).tablas).toHaveLength(10)
  expect(capacidad(e,'30','20','',1,2,1).resultado?.posicion).toBe(15)
  expect(e.ancho).toBe(6)
})

it('avisa si faltan metros y conserva excepciones y dimensiones originales',()=>{
  const e=ejemplo()
  e.distribucion!.ajustes=[{nivel:1,posicion:1,anchoUtilCm:50}]
  expect(tramosDe(e)[0]!.niveles[0]!.espacios[0]!.anchoCm).toBe(50)
  e.distribucion!.tramos![1]!.largoM=7
  expect(avisosDe(e).length).toBeGreaterThan(0)
  expect(e.ancho).toBe(6)
  expect(e.distribucion!.tramos![1]!.largoM).toBe(7)
})
