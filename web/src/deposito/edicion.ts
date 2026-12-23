import { esquinas, rectanguloDe } from './huellas'
import { numeroLibre, type Estanteria, type Punto } from './modelo'
import { AJUSTE_METROS, type Guia } from './movimiento'
import { trasladar } from './estaciones'

export type Eje='x'|'y'
export type Orden='inicio'|'centro'|'fin'|'distribuir'|'separar'
export function limites(piezas:Estanteria[]) {
  const puntos=piezas.flatMap(e=>esquinas(rectanguloDe(e)))
  function rango(eje:Eje) {
    const valores=puntos.map(p=>p[eje])
    const inicio=Math.min(...valores), fin=Math.max(...valores)
    return {inicio,fin,centro:(inicio+fin)/2,largo:fin-inicio}
  }
  return {x:rango('x'),y:rango('y')}
}
export function encerrados(lista:Estanteria[],a:Punto,b:Punto) {
  return lista.filter(e=>esquinas(rectanguloDe(e)).every(p=>
    p.x>=Math.min(a.x,b.x) && p.x<=Math.max(a.x,b.x) &&
    p.y>=Math.min(a.y,b.y) && p.y<=Math.max(a.y,b.y))).map(e=>e.id)
}
export function unidades(lista:Estanteria[]) {
  const grupos=new Map<string,Estanteria[]>()
  for(const e of lista) {
    const clave=e.mueble?.estacion||e.id
    if(!grupos.has(clave)) grupos.set(clave,[])
    grupos.get(clave)!.push(e)
  }
  return [...grupos.values()]
}
export function ordenar(lista:Estanteria[],eje:Eje,orden:Orden,separacion=0) {
  const grupos=unidades(lista).map(p=>({p,...limites(p)[eje]})).sort((a,b)=>a.inicio-b.inicio)
  if(grupos.length<2) return 'Seleccioná al menos dos muebles o estaciones independientes.'
  const marco=limites(lista)[eje]
  const repartir=orden==='distribuir'||orden==='separar'
  const paso=orden==='distribuir'?(marco.largo-grupos.reduce((s,g)=>s+g.largo,0))/(grupos.length-1):separacion
  if(repartir && (!Number.isFinite(paso)||paso< -1e-9)) return 'No hay espacio suficiente para esa separación.'
  let cursor=marco.inicio
  for(const g of grupos) {
    const delta=repartir?cursor-g.inicio:marco[orden]-g[orden]
    trasladar(g.p,eje==='x'?delta:0,eje==='y'?delta:0)
    cursor+=g.largo+Math.max(0,paso)
  }
}
export function copias(lista:Estanteria[],origen:Estanteria[],cantidad:number,eje:Eje,hueco:number,id:()=>string) {
  const paso=limites(origen)[eje].largo+hueco
  const nuevas:Estanteria[]=[]
  for(let n=1;n<=cantidad;n++) {
    const grupos=new Map<string,string>()
    for(const e of origen) {
      const c:Estanteria=JSON.parse(JSON.stringify(e))
      c.id=id()
      c.numero=numeroLibre([...lista,...nuevas],e.pasillo,e.numero+1)
      c[eje]+=paso*n
      const estacion=c.mueble?.estacion
      if(estacion && c.mueble) {
        if(!grupos.has(estacion)) grupos.set(estacion,id())
        c.mueble.estacion=grupos.get(estacion)!
      }
      nuevas.push(c)
    }
  }
  return nuevas
}
export function cambiaBloqueado(antes:Estanteria[],despues:Estanteria[],fijos:Set<string>) {
  if(!fijos.size) return false
  const porId=new Map(despues.map(e=>[e.id,e]))
  return antes.some(e=>fijos.has(e.id) && JSON.stringify(e)!==JSON.stringify(porId.get(e.id)))
}

// Las guías usan bordes proyectados. La aceptación final sigue usando las huellas giradas.
export function magnetismo(lista:Estanteria[],grupo:Estanteria[],delta:Punto) {
  const ids=new Set(grupo.map(e=>e.id))
  const guias:Guia[]=[]
  const ajuste={...delta}
  const moviles=grupo.map(e=>limites([e]))
  const vecinos=lista.filter(e=>!ids.has(e.id)).map(e=>limites([e]))
  for(const eje of ['x','y'] as const) {
    const otro=eje==='x'?'y':'x'
    let mejor=AJUSTE_METROS
    let guia:Guia|undefined
    for(const a of moviles) for(const b of vecinos) {
      if(a[otro].inicio+delta[otro]>b[otro].fin+1 || a[otro].fin+delta[otro]<b[otro].inicio-1) continue
      for(const [desde,hasta] of [[a[eje].inicio,b[eje].fin],[a[eje].fin,b[eje].inicio],
        [a[eje].inicio,b[eje].inicio],[a[eje].fin,b[eje].fin],[a[eje].centro,b[eje].centro]] as const) {
        const d=hasta-desde
        if(Math.abs(d-delta[eje])>=mejor) continue
        mejor=Math.abs(d-delta[eje])
        ajuste[eje]=d
        const punto=(v:number)=>eje==='x'?{x:hasta,y:v}:{x:v,y:hasta}
        guia={a:punto(Math.min(a[otro].inicio+delta[otro],b[otro].inicio)),b:punto(Math.max(a[otro].fin+delta[otro],b[otro].fin))}
      }
    }
    if(guia) guias.push(guia)
  }
  return {ajuste,guias}
}
