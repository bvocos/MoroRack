import { medidasLimitadas } from './imagen'
import type { Punto } from './modelo'
import { area, ladosQueSeCruzan, MAXIMO_PUNTOS } from './contorno'

export function escalaRaster(p:Punto[],metros:number){
  if(p.length!==2||!Number.isFinite(metros)||metros<=0)return 0
  const d=Math.hypot(p[1]!.x-p[0]!.x,p[1]!.y-p[0]!.y)
  return d>0?metros/d:0
}

// Douglas-Peucker iterativo sobre un anillo cerrado.
function simplificar(p:Punto[],t:number){
  const fin=p.length-1
  const pendientes=[[0,fin]]
  const conservar=new Set([0])
  while(pendientes.length){
    const tramo=pendientes.pop()!,i=tramo[0]!,j=tramo[1]!
    const a=p[i]!,b=p[j]!,dx=b.x-a.x,dy=b.y-a.y
    let k=0,max=t*t
    for(let n=i+1;n<j;n++){
      const x=p[n]!.x-a.x,y=p[n]!.y-a.y
      const f=Math.max(0,Math.min(1,(x*dx+y*dy)/(dx*dx+dy*dy||1)))
      const d=(x-f*dx)**2+(y-f*dy)**2
      if(d>max){max=d;k=n}
    }
    if(k){
      conservar.add(k)
      if(conservar.size>MAXIMO_PUNTOS)return []
      pendientes.push([i,k],[k,j])
    }
  }
  const anillo=p.filter((_,i)=>conservar.has(i))
  // Al cerrar, el punto inicial también puede caer en mitad de una pared.
  if(anillo.length>3){
    const a=anillo[anillo.length-1]!,b=anillo[0]!,c=anillo[1]!
    const dx=c.x-a.x,dy=c.y-a.y
    const f=((b.x-a.x)*dx+(b.y-a.y)*dy)/(dx*dx+dy*dy)
    if(f>0 && f<1 && Math.hypot(b.x-a.x-f*dx,b.y-a.y-f*dy)<=t)anillo.shift()
  }
  return anillo
}

export function ortogonal(origen:Punto|undefined,p:Punto){
  if(!origen)return p
  return Math.abs(p.x-origen.x)>=Math.abs(p.y-origen.y)?{x:p.x,y:origen.y}:{x:origen.x,y:p.y}
}

// Una tolerancia mayor que el ancho de una franja puede reducirla a su diagonal.
// Si se pierde la superficie, volver a simplificar desde el borde sin simplificar.
function ajustarBorde(borde:Punto[],detalle:number,cierre:number){
  const superficie=Math.abs(area(borde))
  let t=Math.max(.5,detalle)
  for(let intento=0;intento<10;intento++){
    const puntos=simplificar(borde,t)
    if(!puntos.length)return {puntos:[],aviso:'Se superan los 100 vértices. Aumentá la simplificación o trazá el perímetro manualmente.'}
    if(puntos.length>=3 && Math.abs(area(puntos))>=superficie*.65 && !ladosQueSeCruzan(puntos)){
      const aviso=[t<detalle?'Se redujo la simplificación para conservar la forma.':'',
        cierre?'Cierre aplicado. Revisá los cortes y el desplazamiento del borde interior antes de confirmar.':'']
      return {puntos,aviso:aviso.filter(Boolean).join(' ')}
    }
    if(t<=.5)break
    t=Math.max(.5,t/2)
  }
  return {puntos:[],aviso:'El borde detectado se cruza o no encierra una superficie válida. Ajustá la tolerancia o usá el trazado manual.'}
}

export function vectorizar(im:Pick<ImageData,'data'|'width'|'height'>,color:string,tol:number,cierre:number,detalle:number){
  const {width:w,height:h,data}=im
  const rgb=parseInt(color.slice(1),16)
  const mascara=new Uint8Array(w*h)
  const cola=new Int32Array(w*h)
  let fin=0
  for(let i=0;i<w*h;i++){
    const k=i*4
    if(data[k+3]!>0 && Math.max(Math.abs(data[k]!-(rgb>>16)),Math.abs(data[k+1]!-((rgb>>8)&255)),Math.abs(data[k+2]!-(rgb&255)))<=tol){
      mascara[i]=1
      cola[fin++]=i
    }
  }
  if(!fin)return {puntos:[],aviso:'No encontré ese color. Usá el cuentagotas o aumentá la tolerancia.'}
  // Dilatación limitada a la distancia que el usuario acepta cerrar.
  let inicio=0
  for(let r=0;r<cierre;r++){
    const hasta=fin
    while(inicio<hasta){
      const i=cola[inicio++]!
      for(const j of [i-1,i+1,i-w,i+w]){
        if(mascara[j]===0 && Math.abs(j%w-i%w)<=1){mascara[j]=1;cola[fin++]=j}
      }
    }
  }
  // La región interior más grande evita que textos y marcas aisladas definan el perímetro.
  let mayor=0,primero=-1
  for(let i=0;i<mascara.length;i++){
    if(mascara[i])continue
    let abierto=false
    mascara[i]=2
    cola[0]=i
    fin=1
    for(let q=0;q<fin;q++){
      const j=cola[q]!,x=j%w
      if(x===0||x===w-1||j<w||j>=w*(h-1))abierto=true
      for(const n of [j-w,j+w,j-1,j+1]){
        if(mascara[n]===0 && Math.abs(n%w-x)<=1){mascara[n]=2;cola[fin++]=n}
      }
    }
    if(!abierto && fin>mayor){mayor=fin;primero=i}
  }
  if(mayor<Math.max(32,w*h*.0005))return {puntos:[],aviso:'No hay un perímetro cerrado suficiente. Revisá discontinuidades, color y tolerancia.'}
  const x0=primero%w,y0=Math.floor(primero/w)
  let x=x0,y=y0,dir=0
  const borde:Punto[]=[{x,y}]
  const dx=[1,0,-1,0],dy=[0,1,0,-1]
  // Recorrer las aristas con el interior a la derecha, sin seguir las islas internas.
  for(let n=0;n<4*mayor;n++){
    x+=dx[dir]!;y+=dy[dir]!
    if(x===x0&&y===y0){
      borde.push({x,y})
      return ajustarBorde(borde,detalle,cierre)
    }
    const j=y*w+x
    const celdas=[j,j-1,j-w-1,j-w]
    const nueva=[(dir+1)%4,dir,(dir+3)%4].find(d=>mascara[celdas[d]!]===2 && mascara[celdas[(d+3)%4]!]===1)
    if(nueva===undefined)break
    if(dir!==nueva)borde.push({x,y})
    dir=nueva
  }
  return {puntos:[],aviso:'Borde discontinuo. Revisá la selección.'}
}

export async function imagenRaster(file:File){
  const img=await createImageBitmap(file)
  try{
    const lienzo=document.createElement('canvas')
    const {ancho,alto}=medidasLimitadas(img.width,img.height,1800)
    lienzo.width=ancho
    lienzo.height=alto
    const ctx=lienzo.getContext('2d')!
    ctx.fillStyle='white'
    ctx.fillRect(0,0,lienzo.width,lienzo.height)
    ctx.drawImage(img,0,0,lienzo.width,lienzo.height)
    return lienzo
  }finally{img.close()}
}
