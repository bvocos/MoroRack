import {expect,it} from 'vitest'
import {crearMueble} from './mobiliario'
import {agrupar, alturaVisual, equipos, errorMesa, integrantes, nuevoEquipo, trasladar, type Accesorio} from './estaciones'
import {partesDe} from './muebles3d'
import {ubicaciones3D} from './escena'
import {errorCambio} from './perimetro'
import type {Documento} from './modelo'

function mesa(id:string,x=2,y=2,accesorios:Accesorio[]=[]){
  const e=crearMueble('Mesa',{id,x,y,numero:1,pasillo:1,sectorId:null})
  e.mueble={tipo:'Mesa',estanteInferior:true,estanteSuperior:true,colorSuperficie:'#123456',accesorios}
  return {...e,ancho:1,profundidad:1,alto:.9}
}
it('valida orientación, altura, estantes y apoyo real',()=>{
  const a=nuevoEquipo('Monitor')
  const b={...a,apoyo:'Superior' as const,y:-.25}
  const validar=(...lista:Accesorio[])=>errorMesa(mesa('a',2,2,lista))
  expect(validar(a,a)).toMatch(/superpone/)
  expect(validar({...a,y:-.25},b)).toBeUndefined()
  expect(validar({...a,alto:.7})).toBeTruthy()
  expect(validar({...b,rotacion:45,y:-.1})).toBeTruthy()
  expect(validar({...a,apoyo:'Inferior',y:.41})).toBeTruthy()
  expect(validar({...a,ancho:0})).toBeTruthy()
})
it('las partes giran con la mesa y comparten su transparencia sin ubicaciones',()=>{
  for(const tipo of Object.keys(equipos) as Accesorio['tipo'][]){
    const a={...nuevoEquipo(tipo),apoyo:'Superior' as const,y:-.25,rotacion:10}
    const e=mesa('a',2,2,[a])
    e.rotacion=90
    expect(errorMesa(e)).toBeUndefined()
    expect(ubicaciones3D(e)).toHaveLength(0)
    expect(partesDe(e).every(p=>p.id===e.id && p.z+p.alto/2<=alturaVisual(e)+1e-9)).toBe(true)
    expect(partesDe(e).some(p=>p.rotacion===100 && p.x>2)).toBe(true)
  }
})
it('una L admite otro mueble en el hueco y rechaza la colisión de un solo brazo',()=>{
  const piezas=[mesa('a'),mesa('b',3,2),mesa('c',2,3)]
  agrupar(piezas,'grupo')
  const antes:Documento={plano:{nombre:'Prueba',ancho:10,largo:10,alto:4,croquisEscala:1,croquisX:0,croquisY:0,croquisOpacidad:0},estanterias:[...piezas,mesa('d',5,3)],sectores:[],zonas:[]}
  const despues=structuredClone(antes)
  const grupo=integrantes(despues.estanterias,despues.estanterias[0]!)
  trasladar(grupo,2,0)
  expect(errorCambio(antes,despues)).toBeFalsy()
  trasladar(grupo,.2,0)
  expect(errorCambio(antes,despues)).toMatch(/superponen/)
  agrupar(grupo,null)
  expect(integrantes(grupo,grupo[0]!)).toHaveLength(1)
  expect(grupo.map(e=>e.id)).toEqual(['a','b','c'])
})
