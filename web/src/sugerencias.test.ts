import {expect,it} from 'vitest'
import {prioridades,sugerir,type DatosGuardar} from './sugerencias'
import {planoEjemplo} from './deposito/ejemplo'
import {huecos} from './deposito/contenedores'

function datos():DatosGuardar {
  const e={id:'r',pasillo:1,numero:1,x:2,y:2,rotacion:0,ancho:2,alto:1,profundidad:.5,niveles:1,posicionesPorNivel:2,sectorId:'s'}
  return {
    documento:{...planoEjemplo(()=>crypto.randomUUID()),estanterias:[e]},
    version:1,ubicaciones:huecos(e).map((h,i)=>({...h.destino,id:String(i),codigo:h.codigo,esContenedor:false,zonaId:null,sectorId:null})),
    fijas:[],reservadas:[],productos:['a','b'].map(id=>({id,codigo:'SKU',activo:true,noSeGuarda:false,ubicacionFijaId:null})),
    saldos:[{ubicacionId:'1',articuloId:'a',cantidad:1}],
    medidas:[{id:'a',ancho:50,alto:10,fondo:50,giro:false,capas:1,pesoKg:null,origen:'Medida'}]
  }
}
it('ABC favorece clases compatibles sin reemplazar los filtros ni las prioridades',()=>{
  const d=datos()
  d.saldos[0]!.articuloId='b'
  d.abc={a:'A',b:'A'}
  const opciones=sugerir(d,'a',1,'',prioridades)
  expect(opciones[0]?.motivos).toContain('Comparte rotación A')
  expect(sugerir(d,'a',1,'',{...prioridades,ABC:0})[0]?.motivos).not.toContain('Comparte rotación A')
  d.reservadas=['1']
  expect(sugerir(d,'a',1,'',prioridades).map(o=>o.id)).toEqual(['0'])
})
it('prioriza variante, respeta prioridades configuradas y filtra el sector',()=>{
  const d=datos()
  expect(sugerir(d,'a',1,'s',prioridades).map(o=>o.id)).toEqual(['1','0'])
  expect(sugerir(d,'a',1,'otro',prioridades)).toHaveLength(0)
  expect(sugerir(d,'a',1,'',{...prioridades,variante:0})[0]?.id).toBe('0')
})
it('excluye fijas ajenas, reservas y ubicaciones inactivas',()=>{
  const d=datos()
  d.fijas=['0']
  d.reservadas=['1']
  expect(sugerir(d,'a',1,'',prioridades)).toEqual([])
  d.reservadas=[]
  d.ubicaciones.pop()
  expect(sugerir(d,'a',1,'',prioridades)).toEqual([])
})
it('distingue otra variante con medidas desconocidas de espacio libre',()=>{
  const d=datos()
  d.saldos[0]!.articuloId='b'
  const o=sugerir(d,'a',1,'',prioridades)[0]!
  expect(o.desconocida).toBe(true)
  expect(o.motivos).toContain('Mismo producto')
  d.medidas=[]
  expect(sugerir(d,'a',1,'',prioridades).every(x=>x.desconocida)).toBe(true)
})
it('respeta cantidad existente, giro y capas',()=>{
  const d=datos()
  expect(sugerir(d,'a',2,'',prioridades).map(o=>o.id)).toEqual(['0'])
  const m=d.medidas[0]!
  m.fondo=80
  expect(sugerir(d,'a',1,'',prioridades)).toHaveLength(0)
  m.giro=true
  m.capas=2
  expect(sugerir(d,'a',1,'',prioridades)).toHaveLength(2)
})
it('recomienda el contenedor en lugar de su nicho',()=>{
  const d=datos(),u=d.ubicaciones[0]!
  d.documento.contenedores=[{id:'c',codigo:'CA',tipo:'Cajon',ancho:60,fondo:50,alto:20,destino:u,x:0,z:0,apilable:true}]
  d.ubicaciones.push({...u,id:'c',codigo:'CA',esContenedor:true})
  expect(sugerir(d,'a',1,'',prioridades).map(o=>o.id)).toEqual(['1','c'])
})
