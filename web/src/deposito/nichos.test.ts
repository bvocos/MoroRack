import { expect,it } from 'vitest'
import { desdeUniforme,divisores,ejeComun,errorNichos,moverDivisor,transformar } from './nichos'
import { ubicaciones3D } from './escena'
import { ubicacionesDe,type Estanteria } from './modelo'
import { partesDe } from './muebles3d'
import { capacidad } from './capacidad'

const e:Estanteria={id:'m',pasillo:1,numero:2,x:1,y:2,rotacion:0,ancho:2,alto:2,profundidad:.5,niveles:2,posicionesPorNivel:2,sectorId:null,mueble:{tipo:'Modular'}}
const lista=desdeUniforme(e)
it('convierte la distribución sin cambiar códigos y valida dimensiones',()=>{
  const copia={...e,distribucion:{ajustes:[],nichos:lista}}
  expect(ubicaciones3D(copia).map(u=>u.codigo)).toEqual(ubicaciones3D(e).map(u=>u.codigo))
  expect(errorNichos(e,lista)).toBeNull()
  expect(errorNichos({...e,ancho:1},lista)).toBeTruthy()
  expect(errorNichos(e,[...lista,{...lista[0]!,nivel:5}])).toBeTruthy()
  expect(ejeComun(lista[0]!,lista[3]!)).toBeNull()
  expect(moverDivisor(lista[0]!,lista[1]!,75).map(n=>n.ancho)).toEqual([75,125])
})
it('unión y división parcial mantienen el exterior y la correspondencia 3D',()=>{
  const union=transformar(lista,lista[0]!,lista[2]!,0)!
  expect(union.nichos).toHaveLength(3)
  const corte=transformar(union.nichos,union.nichos[0]!,'x',1)!
  expect(errorNichos(e,corte.nichos)).toBeNull()
  const m={...e,distribucion:{ajustes:[],...corte}}
  const bordes=divisores(corte.nichos,200,200)
  expect(bordes.some(b=>b.ancho===100 && b.z===100)).toBe(true)
  expect(bordes.some(b=>b.alto===100 && b.x===150)).toBe(true)
  expect(ubicacionesDe(m)).toBe(4)
  expect(ubicaciones3D(m).find(u=>u.codigo==='P01-E02-N21-C01')!.z).toBe(1)
  expect(partesDe(m)).toHaveLength(5+bordes.length)
  expect(capacidad(m,'50','50').resultado?.total).toBe(6) // Sin apilar, al unir verticalmente se retira una bandeja.
  expect(m.ancho).toBe(2)
})
