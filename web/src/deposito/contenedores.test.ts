import {expect,it} from 'vitest'
import {huecos,errorContenedores,type Contenedor} from './contenedores'
import {armarEscena} from './escena'
import {capacidad} from './capacidad'
import {planoEjemplo} from './ejemplo'
import {filtrar,detalle,ETIQUETA_PRUEBA} from './etiquetas'
import type {Estanteria} from './modelo'

const e:Estanteria={id:'m',pasillo:1,numero:1,x:2,y:3,rotacion:90,ancho:1,alto:1,profundidad:.5,niveles:1,posicionesPorNivel:1,sectorId:null,mueble:{tipo:'Modular'}}
const h=huecos(e)
const a:Contenedor={id:'a',codigo:'CT-001',tipo:'Cajon',ancho:35,alto:30,fondo:40,apilable:true,x:0,z:0,destino:h[0]!.destino,conStock:true}
const b={...a,id:'b',codigo:'CT-002',x:35,conStock:false}
const c={...a,id:'c',codigo:'CT-003',z:30}

it('admite laterales y pila, exige apoyo, dimensiones positivas y códigos únicos',()=>{
  expect(errorContenedores([a,b,c],h)).toBeNull()
  for(const cambio of [{x:1},{z:29},{z:31},{alto:71},{apilable:false},{fondo:41},{ancho:0},{codigo:a.codigo}])
    expect(errorContenedores([a,b,{...c,...cambio}],h)).toBeTruthy()
  expect(errorContenedores([a,{...b,x:34}],h)).toBeTruthy()
  expect(errorContenedores([a],[])).toBeTruthy()
})
it('descuenta el nicho una sola vez y conserva el código padre en 3D',()=>{
  const lista=[a,b,c]
  expect(capacidad(e,'10','10','',1,1,0,lista).resultado?.total).toBe(36)
  expect(capacidad(e,'10','10').resultado?.total).toBe(50)
  const plano=planoEjemplo(()=>crypto.randomUUID())
  const escena=armarEscena({...plano,estanterias:[e],contenedores:lista})
  expect(escena.porCodigo.get('P01-E01-N01')?.ocupado).toBe(true)
  const u=escena.porCodigo.get(c.codigo)!
  expect(u.z).toBeCloseTo(.45)
  expect(u.y).toBeCloseTo(2.675)
  expect(u.estanteriaId).toBe(e.id)
  expect(armarEscena({...plano,estanterias:[e],contenedores:[{...a,destino:null}]}).porCodigo.has(a.codigo)).toBe(false)
})
it('filtra etiquetas, respeta nichos irregulares y profundidades de doble acceso',()=>{
  const etiqueta={...ETIQUETA_PRUEBA,id:a.id,codigo:a.codigo,contenedor:a.tipo}
  expect(filtrar([etiqueta,ETIQUETA_PRUEBA],{alcance:'contenedores',valor:'',soloPendientes:false})).toEqual([etiqueta])
  expect(detalle(etiqueta)).toContain('removible')
  expect(errorContenedores([a],huecos({...e,distribucion:{ajustes:[],nichos:[{nivel:1,posicion:1,x:0,z:0,ancho:30,alto:80}]}}))).toBeTruthy()
  const dos=huecos({...e,mueble:{tipo:'Rack',acceso:{pasilloB:2,fondos:[{nivel:1,posicion:1,frenteCm:20,reversoCm:30}]}}})
  expect(dos.map(x=>x.fondo)).toEqual([20,30])
  expect(errorContenedores([a],dos)).toBeTruthy()
})
