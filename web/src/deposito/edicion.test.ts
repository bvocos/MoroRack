import {expect,it} from 'vitest'
import {cambiaBloqueado,copias,encerrados,limites,magnetismo,ordenar} from './edicion'
import {crearMueble} from './mobiliario'
import {agrupar} from './estaciones'
import {copia} from './modelo'

function pieza(x:number,y=2,giro=0) {
  return {...crearMueble('Rack',{id:String(x),x,y,pasillo:1,numero:x,sectorId:null}),ancho:2,profundidad:1,rotacion:giro}
}
it('selecciona por las cuatro esquinas y respeta rotaciones',()=>{
  const lista=[pieza(2),pieza(5,2,90)]
  expect(encerrados(lista,{x:6,y:2.9},{x:.5,y:1})).toEqual(['2'])
  expect(encerrados(lista,{x:6,y:3},{x:.5,y:1})).toEqual(['2','5'])
})
it('alinea centros y bordes sin cambiar la distribución de una estación',()=>{
  const lista=[pieza(2),pieza(4,3),pieza(7,6,90)]
  agrupar(lista.slice(0,2),'grupo')
  ordenar(lista,'y','inicio')
  expect(limites([lista[2]!]).y.inicio).toBeCloseTo(1.5)
  ordenar(lista,'y','centro')
  expect(lista[2]!.y).toBeCloseTo(2.5)
  expect(lista[1]!.y-lista[0]!.y).toBe(1)
})
it('distribuye huecos entre bordes y admite una distancia exacta',()=>{
  const lista=[pieza(2),pieza(5,2,90),pieza(12)]
  ordenar(lista,'x','distribuir')
  expect(lista[1]!.x).toBeCloseTo(7)
  ordenar(lista,'x','separar',.25)
  expect(lista[1]!.x).toBeCloseTo(3.75)
  expect(lista[2]!.x).toBeCloseTo(5.5)
})
it('guías y ajuste mueven todas las piezas con el mismo delta',()=>{
  const grupo=[pieza(2),pieza(4)]
  const r=magnetismo([...grupo,pieza(7)],grupo,{x:.95,y:.03})
  expect(r.ajuste).toEqual({x:1,y:0})
  expect(r.guias).toHaveLength(2)
})
it('copias con códigos e identidades nuevas, sin compartir configuración',()=>{
  const lista=[pieza(2),pieza(4)]
  agrupar(lista,'g')
  const nuevas=copias(lista,lista,2,'y',.1,()=>crypto.randomUUID())
  expect(new Set([...lista,...nuevas].map(p=>p.numero)).size).toBe(6)
  expect(new Set(nuevas.map(p=>p.id)).size).toBe(4)
  expect(new Set(nuevas.map(p=>p.mueble?.estacion)).size).toBe(2)
  expect(nuevas[0]!.mueble).not.toBe(lista[0]!.mueble)
  expect(nuevas[0]!.mueble?.estacion).not.toBe('g')
})
it('el bloqueo detecta traslados, reconfiguraciones y bajas',()=>{
  const lista=[pieza(2),pieza(4)]
  const fijos=new Set(['2'])
  expect(cambiaBloqueado(lista,copia(lista),fijos)).toBe(false)
  expect(cambiaBloqueado(lista,[pieza(2,4)],fijos)).toBe(true)
  expect(cambiaBloqueado(lista,[],fijos)).toBe(true)
  expect(cambiaBloqueado(lista,[{...pieza(2),ancho:4}],fijos)).toBe(true)
})
