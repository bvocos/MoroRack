import { expect, it } from 'vitest'
import { Color,Matrix4,PerspectiveCamera,Vector3,BoxGeometry,InstancedMesh,MeshLambertMaterial } from 'three'
import { capas,oclusion,volumen,primerVisible } from './oclusion'
import type { Estanteria } from './modelo'

it('atenúa dos obstáculos, conserva objetivo y fondo, admite interior y recupera',()=>{
  const c=new PerspectiveCamera(50,1,.01,100)
  c.position.set(0,1,10)
  const meta=new Vector3(0,1,0)
  const vs=[9,6,3,0,-4].map(y=>volumen({id:String(y),x:0,y,ancho:2,alto:2,profundidad:1,rotacion:30} as Estanteria))
  const f=oclusion(vs)
  const frame=(t:number,on=true)=>f.actualizar(c,meta,'3',on,t,()=>{})
  for(let n=1;n<=10;n++) frame(n*30)
  expect([...f.ocultos]).toEqual(['9','6'])
  c.position.z=3
  for(let n=11;n<=26;n++) frame(n*30)
  expect([...f.ocultos]).toEqual(['3'])
  frame(820,false)
  expect(vs.every(v=>v.alpha===1)).toBe(true)
})
it('da prioridad al objeto visible y conserva una vía para recuperar el atenuado',()=>{
  const atenuados=new Set(['a','b'])
  expect(primerVisible(['a','b','c'],atenuados,id=>id)).toBe('c')
  expect(primerVisible(['a'],atenuados,id=>id)).toBe('a')
})
it('muestras laterales, histéresis y reposo en una escena grande',()=>{
  const c=new PerspectiveCamera(50,1,.01,100)
  c.position.set(0,1,10)
  const objetivo=new Vector3(0,1,0)
  const datos=Array.from({length:1000},(_,i)=>volumen({id:String(i),x:.36+i*2,y:5,ancho:.3,alto:2,profundidad:1,rotacion:0} as Estanteria))
  const f=oclusion(datos)
  let cambios=0
  const paso=(t:number)=>f.actualizar(c,objetivo,null,true,t,()=>cambios++)
  for(let i=1;i<12;i++) paso(i*30)
  expect([...f.ocultos]).toEqual(['0'])
  expect(paso(360)).toBe(false)
  expect(cambios).toBeLessThan(12)
  c.position.x=-10
  paso(400)
  expect(f.ocultos.has('0')).toBe(true)
  for(let i=15;i<30;i++) paso(i*30)
  expect(f.ocultos.size).toBe(0)
})
it('separa la opacidad por mueble dentro del mismo lote',()=>{
  const m=new InstancedMesh(new BoxGeometry(),new MeshLambertMaterial(),3)
  const l=capas(m,['a','b','a'])
  l.aplicar('a',.25)
  expect(Array.from(m.geometry.getAttribute('visibilidad').array)).toEqual([.25,1,.25])
  expect(l.velo.material.depthWrite).toBe(false)
  l.aplicar('a',1)
  expect(l.velo.visible).toBe(false)
})

it('dibuja sólo instancias atenuadas en orden original sin alterar el picking',()=>{
  const m=new InstancedMesh(new BoxGeometry(),new MeshLambertMaterial(),4)
  for(let i=0;i<4;i++){
    m.setMatrixAt(i,new Matrix4().makeTranslation(i,0,0))
    m.setColorAt(i,new Color(i/4,0,0))
  }
  const l=capas(m,['a','b','a','c'])
  const posiciones=()=>Array.from({length:l.velo.count},(_,i)=>l.velo.instanceMatrix.array[i*16+12])
  expect(l.velo.count).toBe(0)
  l.aplicar('b',.5)
  l.aplicar('a',.25)
  l.sincronizar()
  expect(posiciones()).toEqual([0,1,2])
  l.aplicar('b',1)
  l.sincronizar()
  expect(posiciones()).toEqual([0,2])
  expect(l.velo.instanceColor!.getX(1)).toBe(.5)
  m.setMatrixAt(2,new Matrix4().makeTranslation(9,0,0))
  m.instanceMatrix.needsUpdate=true
  m.setColorAt(2,new Color(1,0,0))
  m.instanceColor!.needsUpdate=true
  l.aplicar('a',.75)
  l.sincronizar()
  expect(posiciones()).toEqual([0,9])
  expect(l.velo.instanceColor!.getX(1)).toBe(1)
  expect(l.velo.geometry.getAttribute('visibilidad').getX(1)).toBe(.75)
  expect(m.count).toBe(4)
  expect(m.instanceMatrix.array[28]).toBe(1)
  l.aplicar('a',1)
  l.sincronizar()
  expect(l.velo.count).toBe(0)
  expect(l.velo.visible).toBe(false)
})
