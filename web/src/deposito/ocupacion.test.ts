import {expect,it} from 'vitest'
import {asignar} from './acceso'
import {capacidad} from './capacidad'
import {huecos,type Contenedor} from './contenedores'
import {planoEjemplo} from './ejemplo'
import type {Estanteria} from './modelo'
import {informe,estado,type Inventario} from './ocupacion'

const e:Estanteria={id:'r',pasillo:1,numero:1,x:2,y:2,rotacion:0,ancho:1,alto:1,profundidad:.5,niveles:1,posicionesPorNivel:1,sectorId:null,mueble:{tipo:'Rack',acceso:{pasilloB:2,fondos:[]}}}
const destino=huecos(e)[0]!.destino
const a:Contenedor={id:'a',codigo:'CT-A',tipo:'Cajon',ancho:40,fondo:40,alto:30,destino,x:0,z:0,apilable:true}
const b={...a,id:'b',codigo:'CT-B',z:30}
const base:Inventario={version:1,ubicaciones:[{...destino,id:'u',esContenedor:false,zonaId:null}],fijas:['u'],
  saldos:[{ubicacionId:'u',articuloId:'p',cantidad:2}],
  medidas:[{id:'p',ancho:10,alto:10,fondo:10,giro:false,capas:null,pesoKg:null,origen:'Medida'}]}
function calcular(datos=base,contenedores:Contenedor[]=[],pieza=e){
  return informe({...planoEjemplo(()=>crypto.randomUUID()),estanterias:[pieza],contenedores},datos)
}
it('no duplica acceso compartido y respeta el reparto de fondos',()=>{
  const {total}=calcular()
  expect(total).toMatchObject({fisica:.5,huella:.5,util:.5,asignada:.5,superficie:.5,ubicaciones:1,ocupadas:1,ocupada:.002,disponible:.498})
  const dividido:Estanteria={...e,mueble:{tipo:'Rack',acceso:asignar(e,1,1,{frenteCm:20,reversoCm:25})}}
  const r=calcular(base,[],dividido)
  expect(r.total).toMatchObject({ubicaciones:2,ocupadas:1,asignada:.2,util:.45})
  expect(r.total.disponible).toBeCloseTo(.448)
})
it('sustituye el nicho por contenedores, sin duplicar asignación ni saldos',()=>{
  const r=calcular({...base,fijas:['u','a'],saldos:[{...base.saldos[0]!,ubicacionId:'a'}]},[a,b])
  expect(r.total.ubicaciones).toBe(2)
  expect(r.total.ocupadas).toBe(1)
  expect(r.total.ocupada).toBe(.002)
  expect(r.total.util).toBeCloseTo(.096)
  expect(r.total.asignada).toBeCloseTo(.096)
  expect(r.total.superficie).toBeCloseTo(.32)
  const nivel=r.muebles.get('r')!.hijos.get('1')!.hijos.get('1')!
  expect(nivel.util).toBe(r.total.util)
  expect(nivel.hijos.get(huecos(e)[0]!.codigo)!.hijos.size).toBe(2)
})
it('no libera un espacio parcialmente desconocido ni mezcla saldos externos',()=>{
  const r=calcular({...base,saldos:[...base.saldos,{ubicacionId:'u',articuloId:'x',cantidad:1},{ubicacionId:'z',articuloId:'p',cantidad:4}],
    medidas:[...base.medidas,{...base.medidas[0]!,id:'x',alto:null}]})
  expect(r.total).toMatchObject({incompletas:1,ocupadas:1,ocupada:.002,disponible:0})
  expect(estado(r.total)).toBe('desconocido')
  expect(r.fuera).toBe(1)
})
it('distingue estimación, sobreocupación y volumen de los demás espacios',()=>{
  const r=calcular({...base,medidas:[{...base.medidas[0]!,origen:'Estimada',alto:10000}]},[],{...e,niveles:2})
  expect(r.total.estimadas).toBe(1)
  expect(r.total.disponible).toBeCloseTo(.25)
  expect(estado(r.total)).toBe('lleno')
})
it('solo gira en la base y apila hasta el límite autorizado y la altura útil',()=>{
  const cajas=(giro:boolean,capas:number)=>capacidad(e,'40','60','30',1,1,0,[],giro,capas).resultado?.total
  expect(cajas(false,1)).toBe(0)
  expect(cajas(true,1)).toBe(1)
  expect(cajas(true,2)).toBe(2)
  expect(cajas(true,8)).toBe(3)
})
