import { copia, nuevoId, numeroLibre, type Documento, type Estanteria, type Punto } from './modelo'
import { copiarMueble } from './mobiliario'
import type { Contenedor, Destino } from './contenedores'

type Configuracion = Omit<Estanteria,'id'|'pasillo'|'numero'|'sectorId'|'x'|'y'>
type Recipiente = Omit<Contenedor,'id'|'codigo'|'conStock'|'destino'> & { destino:Omit<Destino,'estanteriaId'> }
export interface Plantilla {
  id:string
  nombre:string
  descripcion:string
  categoria:string
  pieza:Configuracion
  contenedores:Recipiente[]
}

export function capturar(e:Estanteria, lista:Contenedor[]) {
  const {id,pasillo,numero,sectorId,x,y,...pieza}=copia(copiarMueble(e))
  if(pieza.mueble) delete pieza.mueble.estacion
  const contenedores:Recipiente[]=[]
  for(const c of lista) {
    if(c.destino?.estanteriaId!==id) continue
    const {nivel,posicion,caraB}=c.destino
    const {tipo,ancho,alto,fondo,x,z,apilable}=c
    contenedores.push({tipo,ancho,alto,fondo,x,z,apilable,destino:{nivel,posicion,caraB}})
  }
  return {pieza,contenedores}
}

export function instanciar(t:Plantilla,d:Documento,pasillo:number,centro:Punto) {
  const pieza:Estanteria={...copia(t.pieza),id:nuevoId(),pasillo,numero:numeroLibre(d.estanterias,pasillo),sectorId:null,...centro}
  const usados=new Set([...(d.contenedores??[]),...d.zonas].map(c=>c.codigo.toUpperCase()))
  const contenedores:Contenedor[]=t.contenedores.map(c=>{
    let codigo:string
    do { codigo='CT-'+nuevoId().replaceAll('-','').slice(0,16).toUpperCase() } while(usados.has(codigo))
    usados.add(codigo)
    return {...c,id:nuevoId(),codigo,conStock:false,destino:{...c.destino,estanteriaId:pieza.id}}
  })
  return {pieza,contenedores}
}
