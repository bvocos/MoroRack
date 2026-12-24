import { claveDestino, espaciosUtiles, type Contenedor, type Destino } from './contenedores'
import { almacena } from './mobiliario'
import { avisosDe } from './modulosRack'
import { codigoEstanteria, type Documento } from './modelo'

export interface Medidas {
  ancho:number|null
  alto:number|null
  fondo:number|null
  pesoKg:number|null
  origen:'Medida'|'Estimada'|'Desconocida'
  giro:boolean
  capas:number|null
}
export interface Inventario {
  version:number
  ubicaciones:(Destino & {id:string; esContenedor:boolean; zonaId:string|null})[]
  fijas:string[]
  saldos:{ubicacionId:string; articuloId:string; cantidad:number}[]
  medidas:(Medidas & {id:string})[]
}
export const leyenda = {
  vacio:['Vacío','#28969a'],
  parcial:['Hasta 80 %','#559447'],
  alto:['Más de 80 %','#d38a12'],
  lleno:['100 % o más','#c44242'],
  desconocido:['Sin datos suficientes','#778195'],
} as const
export interface Indicador {
  nombre:string
  superficie:number
  util:number
  asignada:number
  ocupada:number
  disponible:number
  ocupadas:number
  ubicaciones:number
  incompletas:number
  estimadas:number
  fisica?:number
  huella?:number
  hijos:Map<string,Indicador>
}
function fila(nombre:string):Indicador {
  return {nombre,superficie:0,util:0,asignada:0,ocupada:0,disponible:0,ocupadas:0,
    ubicaciones:0,incompletas:0,estimadas:0,hijos:new Map()}
}
function hijo(p:Indicador,id:string,nombre:string) {
  if(!p.hijos.has(id)) p.hijos.set(id,fila(nombre))
  return p.hijos.get(id)!
}
export function estado(i:Indicador) {
  if(i.incompletas || !i.util) return 'desconocido'
  if(!i.ocupadas) return 'vacio'
  const proporcion=i.ocupada/i.util
  return proporcion>=1-1e-9?'lleno':proporcion>.8?'alto':'parcial'
}
export interface Espacio {
  id:string; padre:string; sector:string|null; indicador:Indicador
  medidas:{ ancho:number; alto:number; fondo:number }
  contenido:Inventario['saldos']
}
export function informe(d:Documento, datos:Inventario, visitar?:(espacio:Espacio)=>void) {
  const total=fila('Depósito')
  const muebles=new Map<string,Indicador>()
  const colores=new Map<string,string>()
  const medidas=new Map(datos.medidas.map(m=>[m.id,m]))
  const fijas=new Set(datos.fijas)
  const destinos=new Map<string,string>()
  for(const u of datos.ubicaciones) if(!u.esContenedor && !u.zonaId) destinos.set(claveDestino(u),u.id)
  const saldos=new Map<string,Inventario['saldos']>()
  for(const s of datos.saldos) {
    if(!saldos.has(s.ubicacionId)) saldos.set(s.ubicacionId,[])
    saldos.get(s.ubicacionId)!.push(s)
  }
  const contenedores=new Map<string,Contenedor[]>()
  for(const c of d.contenedores??[]) if(c.destino) {
    const id=c.destino.estanteriaId
    if(!contenedores.has(id)) contenedores.set(id,[])
    contenedores.get(id)!.push(c)
  }
  const sectores=new Map(d.sectores.map(s=>[s.id,s.nombre]))
  for(const e of d.estanterias) {
    if(!almacena(e)) continue
    const sector=hijo(total,e.sectorId??'sin-sector',sectores.get(e.sectorId??'')??'Sin sector')
    const m=hijo(sector,e.id,codigoEstanteria(e))
    muebles.set(e.id,m)
    for(const r of [total,sector,m]) {
      r.huella=(r.huella??0)+e.ancho*e.profundidad
      r.fisica=(r.fisica??0)+e.ancho*e.profundidad*e.alto
    }
    const invalida=!e.distribucion?.nichos && avisosDe(e).length>0
    for(const {h,unidades} of espaciosUtiles(e,contenedores.get(e.id)??[])) {
      const {nivel,posicion}=h.destino
      const tramo=Math.floor(posicion/100)+1
      const t=hijo(m,String(tramo),'Tramo '+tramo)
      const n=hijo(t,String(nivel),'Nivel '+nivel)
      const nicho=hijo(n,h.codigo,h.codigo)
      const padre=destinos.get(claveDestino(h.destino))
      for(const u of unidades) {
        const movil='id' in u
        const id=movil?u.id:padre
        const hoja=movil?hijo(nicho,u.id,u.codigo):nicho
        const contenido=id?saldos.get(id)??[]:[]
        if(id) saldos.delete(id)
        const area=u.ancho*u.fondo/1e4
        const volumen=area*u.alto/100
        let ocupado=0, estimada=false, incompleta=invalida || !(volumen>0 && Number.isFinite(volumen))
        for(const s of contenido) {
          const p=medidas.get(s.articuloId)
          if(!p?.ancho || !p.fondo || !p.alto || p.origen==='Desconocida' || s.cantidad<=0) {
            incompleta=true
            continue
          }
          const v=p.ancho*p.fondo*p.alto*s.cantidad/1e6
          if(!Number.isFinite(v) || v<=0) incompleta=true
          else ocupado+=v
          if(p.origen==='Estimada') estimada=true
        }
        const asignada=!!((id && fijas.has(id))||(padre && fijas.has(padre)))
        const ruta=[total,sector,m,t,n,nicho]
        if(movil) ruta.push(hoja)
        for(const r of ruta) {
          r.ubicaciones++
          if(contenido.length) r.ocupadas++
          if(estimada) r.estimadas++
          if(incompleta) r.incompletas++
          if(!invalida && volumen>0 && Number.isFinite(volumen)) {
            r.superficie+=area
            r.util+=volumen
            if(asignada) r.asignada+=volumen
            if(!incompleta) r.disponible+=Math.max(0,volumen-ocupado)
          }
          r.ocupada+=ocupado
        }
        if(id && padre && !invalida && volumen>0 && Number.isFinite(volumen))
          visitar?.({id,padre,sector:e.sectorId??null,indicador:hoja,medidas:u,contenido})
        colores.set(u.codigo,leyenda[estado(hoja)][1])
      }
      colores.set(h.codigo,leyenda[estado(nicho)][1])
    }
    colores.set(e.id,leyenda[estado(m)][1])
  }
  return {total,muebles,colores,fuera:saldos.size}
}
