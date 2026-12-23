import { esquinas, seSuperponen } from './huellas'
import type { Estanteria } from './modelo'

export const equipos = {
  Computadora: [.18,.4,.4,'#374151'],
  Monitor: [.48,.18,.38,'#243747'],
  Impresora: [.35,.28,.22,'#94a3b8'],
  Lector: [.09,.14,.18,'#118375'],
  Caja: [.32,.24,.22,'#bf8447'],
  Embalaje: [.22,.12,.12,'#ddba79'],
} as const
export interface Accesorio {
  tipo: keyof typeof equipos
  apoyo: 'Tablero'|'Inferior'|'Superior'
  x:number
  y:number
  ancho:number
  profundidad:number
  alto:number
  rotacion:number
}
export function nuevoEquipo(tipo:Accesorio['tipo']):Accesorio {
  const [ancho,profundidad,alto]=equipos[tipo]
  return {tipo,apoyo:'Tablero',x:0,y:0,ancho,profundidad,alto,rotacion:0}
}
export const espesor = (e:Estanteria)=>Math.min(.04,e.alto/12,e.ancho/12,e.profundidad/12)
export function apoyo(e:Estanteria,a:Accesorio) {
  if(a.apoyo==='Inferior') return e.alto*.19+espesor(e)/2
  return e.alto+(a.apoyo==='Superior' ? .6 : 0)
}
export function alturaVisual(e:Estanteria) {
  const m=e.mueble
  if(m?.tipo!=='Mesa') return e.alto
  return Math.max(e.alto+(m.estanteSuperior ? .6 : 0),...(m.accesorios??[]).map(a=>apoyo(e,a)+a.alto))
}
export function errorMesa(e:Estanteria) {
  const m=e.mueble
  if(m?.tipo!=='Mesa') return
  const t=espesor(e)
  const lista=m.accesorios??[]
  if(lista.length>64) return 'Se admiten hasta 64 accesorios por mesa.'
  const rect=(a:Accesorio)=>({...a,largo:a.profundidad})
  for(const [i,a] of lista.entries()) {
    if(![a.x,a.y,a.ancho,a.profundidad,a.alto,a.rotacion].every(Number.isFinite) ||
       Math.min(a.ancho,a.profundidad,a.alto)<=0 || Math.abs(a.rotacion)>360)
      return 'Completá las medidas positivas y el giro entre -360° y 360°.'
    const inf=a.apoyo==='Inferior', sup=a.apoyo==='Superior'
    if((inf&&!m.estanteInferior)||(sup&&!m.estanteSuperior)) return 'Reubicá los accesorios antes de quitar su estante.'
    const margen=inf||(!sup&&m.estanteSuperior)?1.5*t:0
    const esquinasA=esquinas(rect(a))
    if(esquinasA.some(p=>Math.abs(p.x)>e.ancho/2-margen+1e-9 || p.y < -e.profundidad/2+(inf?t/2:0)-1e-9 ||
        p.y>(sup?0:e.profundidad/2)-(inf?t/2:0)+1e-9) ||
       (inf && a.alto>e.alto*.81-2.5*t+1e-9) ||
       (!inf&&!sup&&m.estanteSuperior&&a.alto>.6-t+1e-9&&esquinasA.some(p=>p.y< -1e-9)))
      return a.tipo+' fuera del apoyo útil o sin altura libre.'
    if(lista.slice(0,i).some(b=>b.apoyo===a.apoyo&&seSuperponen(rect(a),rect(b),1e-9)))
      return a.tipo+' se superpone con otro accesorio.'
  }
}
export function integrantes(lista:Estanteria[],e:Estanteria) {
  const id=e.mueble?.estacion
  return id?lista.filter(p=>p.mueble?.estacion===id):[e]
}
export function agrupar(lista:Estanteria[],id:string|null) {
  for(const e of lista) e.mueble={...(e.mueble??{tipo:'Rack' as const}),estacion:id}
}
export function trasladar(lista:Estanteria[],dx:number,dy:number) {
  for(const e of lista) { e.x+=dx; e.y+=dy }
}
