import {computed,reactive,ref,type Ref} from 'vue'
import {Historial} from './historial'
import {leerPuntos,partirLado} from './contorno'
import {ortogonal} from './raster'
import type {Punto} from './modelo'

export function trazadoRaster(texto:Ref<string>,recorte:Ref<string>,width:number,height:number){
  const exterior=computed(()=>leerPuntos(texto.value))
  const herramienta=ref<'color'|'escala'|'editar'|'pan'>('color')
  const cerrado=ref(true),ajuste=ref(false),seleccion=ref(-1)
  const estado=()=>({texto:texto.value,cerrado:cerrado.value})
  const historial=reactive(new Historial<ReturnType<typeof estado>>())
  const automatico=ref(true)
  function escribir(ps:Punto[]){
    texto.value=ps.map(p=>p.x+'; '+p.y).join('\n')
  }
  function modificar(ps:Punto[],cerrar=cerrado.value,indice=-1){
    historial.registrar(estado())
    automatico.value=false
    herramienta.value='editar'
    escribir(ps)
    cerrado.value=cerrar
    seleccion.value=indice
  }
  function deshacer(){
    const anterior=historial.deshacer(estado())
    if(!anterior)return
    texto.value=anterior.texto
    cerrado.value=anterior.cerrado
    seleccion.value=-1
    herramienta.value='editar'
    automatico.value=false
  }
  function insertar(){
    const i=seleccion.value
    if(i<0 || (!cerrado.value && i===exterior.value.puntos.length-1))return
    modificar(partirLado(exterior.value.puntos,i),cerrado.value,i+1)
  }
  function eliminar(){
    if(seleccion.value<0)return
    const ps=exterior.value.puntos.filter((_,i)=>i!==seleccion.value)
    modificar(ps,cerrado.value && ps.length>=3)
  }
  function cerrar(){
    const ps=exterior.value.puntos.slice()
    if(ps.length<3)return
    const a=ps[0]!,b=ps[ps.length-1]!
    if(ajuste.value && a.x!==b.x && a.y!==b.y){
      const anterior=ps[ps.length-2]!
      ps.push(anterior.x===b.x?{x:a.x,y:b.y}:{x:b.x,y:a.y})
    }
    modificar(ps,true)
  }
  const ventana=computed(()=>{
    const [x=0,y=0,w=width,h=height]=recorte.value?recorte.value.split(' ').map(Number):[]
    return {x,y,w,h}
  })
  function encuadrar(x:number,y:number,w:number,h:number){
    recorte.value=[Math.min(width-w,Math.max(0,x)),Math.min(height-h,Math.max(0,y)),w,h].join(' ')
  }
  function zoom(factor:number,centro?:Punto){
    const {x,y,w,h}=ventana.value
    const k=Math.max(1/32,Math.min(1,w/width*factor))
    const cx=centro?.x??x+w/2,cy=centro?.y??y+h/2
    if(k===1){recorte.value='';return}
    encuadrar(cx-(cx-x)*width*k/w,cy-(cy-y)*height*k/h,width*k,height*k)
  }
  function posicion(e:MouseEvent){
    const m=(e.currentTarget as SVGSVGElement).getScreenCTM()!
    return new DOMPoint(e.clientX,e.clientY).matrixTransform(m.inverse())
  }
  let gesto:{id:number;inicio:Punto;indice:number;antes:ReturnType<typeof estado>;mueve:boolean;vista:typeof ventana.value;escala:number}|undefined
  function iniciar(e:PointerEvent){
    if(gesto||e.button!==0)return
    const svg=e.currentTarget as SVGSVGElement
    const inicio=posicion(e)
    const escala=svg.getScreenCTM()!.a
    let indice=-1
    if(herramienta.value==='editar'){
      let minimo=14/escala
      exterior.value.puntos.forEach((p,i)=>{
        const distancia=Math.hypot(p.x-inicio.x,p.y-inicio.y)
        if(distancia<minimo){minimo=distancia;indice=i}
      })
    }
    gesto={id:e.pointerId,inicio,indice,antes:estado(),mueve:false,vista:ventana.value,escala}
    svg.setPointerCapture(e.pointerId)
  }
  function mover(e:PointerEvent){
    const g=gesto
    if(!g||g.id!==e.pointerId)return
    const p=posicion(e)
    const dx=p.x-g.inicio.x,dy=p.y-g.inicio.y
    if(!g.mueve && Math.hypot(dx,dy)*g.escala<3)return
    g.mueve=true
    if(herramienta.value==='pan'){
      const {x,y,w,h}=ventana.value
      encuadrar(x-dx,y-dy,w,h)
    }else if(g.indice>=0){
      const ps=exterior.value.puntos.slice()
      const destino={x:Math.round(Math.max(0,Math.min(width,p.x))),y:Math.round(Math.max(0,Math.min(height,p.y)))}
      ps[g.indice]=ajuste.value?ortogonal(ps[g.indice-1]??ps[1],destino):destino
      escribir(ps)
      seleccion.value=g.indice
    }
  }
  function terminar(e:PointerEvent,tocar:(p:Punto)=>void){
    const g=gesto
    if(!g||g.id!==e.pointerId)return
    gesto=undefined
    if(g.mueve){
      if(g.antes.texto!==texto.value){historial.registrar(g.antes);automatico.value=false}
      return
    }
    const p=g.inicio
    if(p.x<0||p.y<0||p.x>=width||p.y>=height)return
    if(herramienta.value==='pan')return
    if(herramienta.value!=='editar'){tocar(p);return}
    const ps=exterior.value.puntos
    if(g.indice>=0){
      seleccion.value=g.indice
      if(!cerrado.value && !g.indice && ps.length>=3)cerrar()
    }else if(!cerrado.value){
      const destino={x:Math.round(p.x),y:Math.round(p.y)}
      modificar([...ps,ajuste.value?ortogonal(ps[ps.length-1],destino):destino],false,ps.length)
    }else seleccion.value=-1
  }
  function cancelar(){
    if(gesto)texto.value=gesto.antes.texto
    gesto=undefined
  }
  return {exterior,herramienta,cerrado,ajuste,seleccion,historial,automatico,escribir,modificar,deshacer,
    insertar,eliminar,cerrar,ventana,zoom,posicion,iniciar,mover,terminar,cancelar}
}
