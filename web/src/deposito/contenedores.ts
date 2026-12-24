import { regionesDe } from './acceso'
import { almacena } from './mobiliario'
import { codigoUbicacion, type Estanteria } from './modelo'
import { tramosDe } from './modulosRack'

export interface Destino {
  estanteriaId:string
  nivel:number
  posicion:number
  caraB:boolean
}
export interface Contenedor {
  id:string
  codigo:string
  tipo:'Cajon'|'Contenedor'
  destino:Destino|null
  ancho:number
  alto:number
  fondo:number
  x:number
  z:number
  apilable:boolean
  conStock?:boolean
}
export interface Hueco {
  destino:Destino
  codigo:string
  ancho:number
  alto:number
  fondo:number
  x:number
  z:number
  centroY:number
}
export const claveDestino=(d?:Destino|null)=>d?[d.estanteriaId,d.nivel,d.posicion,Number(d.caraB)].join('/'):''
export const mismo=(a:Destino|null,b:Destino)=>claveDestino(a)===claveDestino(b)

// Un nicho equipado aporta únicamente los espacios de sus contenedores.
export function espaciosUtiles(e: Estanteria, lista: Contenedor[]) {
  const grupos = new Map<string, Contenedor[]>()
  for (const c of lista) {
    if (c.destino?.estanteriaId !== e.id) continue
    const clave = claveDestino(c.destino)
    if (!grupos.has(clave)) grupos.set(clave, [])
    grupos.get(clave)!.push(c)
  }
  return huecos(e).map(h => ({ h, unidades: grupos.get(claveDestino(h.destino)) ?? [h] }))
}

// Coordenadas útiles en cm desde la esquina inferior izquierda. El fondo se alinea con la cara de acceso.
export function huecos(e:Estanteria):Hueco[] {
  if(!almacena(e)) return []
  const destino=(nivel:number,posicion:number,caraB=false)=>({estanteriaId:e.id,nivel,posicion,caraB})
  if(e.distribucion?.nichos) return e.distribucion.nichos.map(n=>({
    ...n,destino:destino(n.nivel,n.posicion),codigo:codigoUbicacion(e,n.nivel,n.posicion),
    fondo:e.profundidad*100,centroY:0
  }))
  const regiones=regionesDe(e)
  return tramosDe(e).flatMap(t=>t.niveles.flatMap(n=>n.espacios.flatMap((c,i)=>{
    const pos=t.indice*100+i+1
    return regiones(n.nivel,pos).map(r=>({
      destino:destino(n.nivel,pos,r.segunda),codigo:codigoUbicacion(e,n.nivel,pos,r.segunda),
      ancho:c.anchoCm,alto:c.alturaCm,fondo:r.cm,centroY:r.centroY*100,
      x:(e.ancho/2+t.x+c.x-c.anchoDibujo/2)*100,z:n.z*100
    }))
  })))
}

export function errorContenedores(lista:Contenedor[],espacios:Hueco[]) {
  return problemasContenedores(lista,espacios).next().value?.texto ?? null
}

export function* problemasContenedores(lista:Contenedor[],espacios:Hueco[]): Generator<{texto:string; afectados:Contenedor[]},void> {
  const eps=1e-8
  const porClave=new Map(espacios.map(h=>[claveDestino(h.destino),h]))
  const grupos=new Map<string,Contenedor[]>()
  const codigos=new Map<string,Contenedor>()
  for(const c of lista){
    if(!/^[A-Z0-9][A-Z0-9-]{1,19}$/.test(c.codigo)||/^P\d{2}-E\d{2}/.test(c.codigo))
      yield {texto:'Usá de 2 a 20 letras, números o guiones y evitá códigos de estantería.', afectados:[c]}
    const previo=codigos.get(c.codigo)
    if(previo) yield {texto:'El código ya está en uso.', afectados:[previo,c]}
    else codigos.set(c.codigo,c)
    if(![c.ancho,c.alto,c.fondo,c.x,c.z].every(Number.isFinite)||Math.min(c.ancho,c.alto,c.fondo)<=0||Math.min(c.x,c.z)<0)
      yield {texto:'Ingresá medidas positivas y coordenadas desde cero.', afectados:[c]}
    if(!c.destino) continue
    const clave=claveDestino(c.destino)
    const h=porClave.get(clave)
    if(!h) {
      yield {texto:'Reubicá o retirá '+c.codigo+' antes de eliminar su nicho.', afectados:[c]}
      continue
    }
    if(c.x+c.ancho>h.ancho+eps||c.z+c.alto>h.alto+eps||c.fondo>h.fondo+eps)
      yield {texto:c.codigo+' excede las medidas de '+h.codigo+'.', afectados:[c]}
    if(!grupos.has(clave)) grupos.set(clave,[])
    grupos.get(clave)!.push(c)
  }
  for(const grupo of grupos.values()) for(const [i,c] of grupo.entries()){
    let apoyo=c.z===0
    for(const [j,b] of grupo.entries()){
      if(c.id===b.id) continue
      if(i<j && c.x<b.x+b.ancho-eps && b.x<c.x+c.ancho-eps && c.z<b.z+b.alto-eps && b.z<c.z+c.alto-eps)
        yield {texto:c.codigo+' y '+b.codigo+' se superponen.', afectados:[c,b]}
      if(c.apilable && b.apilable && b.z<c.z && Math.abs(c.z-b.z-b.alto)<=eps && c.x>=b.x-eps &&
        c.x+c.ancho<=b.x+b.ancho+eps && c.fondo<=b.fondo+eps) apoyo=true
    }
    if(!apoyo) yield {texto:c.codigo+' necesita apoyo completo. Ambos contenedores deben admitir apilamiento.', afectados:[c]}
  }
}
