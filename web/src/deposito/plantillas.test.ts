import {it,expect} from 'vitest'
import {capturar,instanciar} from './plantillas'
import {crearMueble} from './mobiliario'
import {planoEjemplo} from './ejemplo'
import {nuevoId} from './modelo'
import type {Contenedor} from './contenedores'

it('regenera identidad y códigos de cada copia y separa los contenedores del saldo',()=>{
  const e=crearMueble('Modular',{id:'original',x:9,y:5,pasillo:1,numero:1,sectorId:'sector'})
  const c:Contenedor={id:'c',tipo:'Cajon',codigo:'CT-01',conStock:true,x:3,z:0,ancho:15,alto:20,fondo:25,apilable:true,
    destino:{estanteriaId:e.id,nivel:1,posicion:1,caraB:false}}
  const t={id:'t',nombre:'Modelo',categoria:'Ropa',descripcion:'',...capturar(e,[c,{...c,destino:null}])}
  const d={...planoEjemplo(nuevoId),estanterias:[e]}
  const a=instanciar(t,d,1,{x:1,y:2})
  d.estanterias.push(a.pieza)
  const b=instanciar(t,d,1,{x:3,y:4})
  expect(t.pieza).not.toHaveProperty('id')
  expect(t.pieza).not.toHaveProperty('x')
  expect(a.pieza).toMatchObject({numero:2,x:1,y:2,sectorId:null})
  expect(b.pieza.numero).toBe(3)
  expect(a.contenedores).toHaveLength(1)
  expect(a.contenedores[0]).toMatchObject({conStock:false,x:3,destino:{estanteriaId:a.pieza.id}})
  expect(new Set([c,a.contenedores[0]!,b.contenedores[0]!].map(p=>p.codigo)).size).toBe(3)
  expect(new Set([c,a.contenedores[0]!,b.contenedores[0]!].map(p=>p.id)).size).toBe(3)
})
it('conserva accesorios y acabados sin compartir referencias ni estación',()=>{
  const e=crearMueble('Mesa',{id:'m',x:2,y:1,pasillo:1,numero:1,sectorId:null})
  e.mueble={tipo:'Mesa',estacion:'g',colorSuperficie:'#334455',estanteInferior:true,superficie:'Madera',
    accesorios:[{tipo:'Caja',apoyo:'Tablero',x:0,y:0,alto:.1,ancho:.2,profundidad:.2,rotacion:0}]}
  const t={id:'t',nombre:'Mesa',categoria:'Armado',descripcion:'',...capturar(e,[])}
  const a=instanciar(t,planoEjemplo(nuevoId),1,{x:0,y:0})
  e.mueble.accesorios![0]!.alto=.4
  if(t.pieza.mueble?.tipo==='Mesa') t.pieza.mueble.accesorios![0]!.alto=.5
  expect(a.pieza.mueble).toMatchObject({superficie:'Madera',accesorios:[{alto:.1}]})
  expect(a.pieza.mueble).not.toHaveProperty('estacion')
})
