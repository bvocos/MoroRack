import type { Estanteria } from './modelo'
import { distribuir, type Rack } from './modulosRack'

// Coordenadas en centímetros desde la esquina inferior izquierda.
// Nivel y posición son claves operativas independientes de la geometría.
export interface Nicho {
  nivel:number
  posicion:number
  x:number
  z:number
  ancho:number
  alto:number
}
export const claveNicho = (n:Nicho) => n.nivel*100+n.posicion
const EPS = 1e-8
const igual = (a:number,b:number) => Math.abs(a-b)<EPS

export function desdeUniforme(e:Estanteria):Nicho[] {
  return distribuir(e).niveles.flatMap(n=>n.espacios.map((c,i)=>({
    nivel:n.nivel, posicion:i+1, x:Math.max(0,(e.ancho/2+c.x-c.anchoDibujo/2)*100),
    z:n.z*100, ancho:c.anchoCm, alto:c.alturaCm
  })))
}

export function errorNichos(e:Pick<Rack,'ancho'|'alto'>, lista:Nicho[]) {
  const claves=new Set<number>()
  for (const [i,n] of lista.entries()) {
    if (claves.has(claveNicho(n))) return 'Hay códigos de nicho repetidos.'
    claves.add(claveNicho(n))
    if (![n.x,n.z,n.ancho,n.alto].every(Number.isFinite) || n.ancho<=0 || n.alto<=0)
      return 'El ancho y la altura deben ser positivos.'
    if(n.x<0 || n.z<0 || n.x+n.ancho>e.ancho*100+EPS || n.z+n.alto>e.alto*100+EPS)
      return 'Hay un nicho fuera de las dimensiones exteriores.'
    for (let j=0;j<i;j++) {
      const b=lista[j]!
      if(n.x+EPS<b.x+b.ancho && b.x+EPS<n.x+n.ancho && n.z+EPS<b.z+b.alto && b.z+EPS<n.z+n.alto)
        return 'Los nichos se superponen. Mové el divisor compartido o reducí primero el vecino.'
    }
  }
  return null
}

export function ejeComun(a:Nicho,b:Nicho) {
  if(igual(a.z,b.z) && igual(a.alto,b.alto) && (igual(a.x+a.ancho,b.x)||igual(b.x+b.ancho,a.x))) return 'x'
  if(igual(a.x,b.x) && igual(a.ancho,b.ancho) && (igual(a.z+a.alto,b.z)||igual(b.z+b.alto,a.z))) return 'z'
  return null
}

export function moverDivisor(a:Nicho,b:Nicho,valor:number):Nicho[] {
  const eje=ejeComun(a,b)
  if(!eje) return []
  const [p,q]=a[eje]<b[eje]?[a,b]:[b,a]
  const d=eje==='x'?'ancho':'alto'
  return [{...p,[d]:valor-p[eje]},{...q,[eje]:valor,[d]:q[eje]+q[d]-valor}]
}

// Las altas usan N21 en adelante, fuera del rango de la matriz uniforme.
// Al retirar las claves originales se activa la protección de saldos y etiquetas.
export function transformar(lista:Nicho[],a:Nicho,operacion:'x'|'z'|Nicho,ultimo:number) {
  const unir=typeof operacion==='object'
  if(unir && !ejeComun(a,operacion)) return null
  const nuevos:Nicho[]=[]
  function alta(n:Nicho) {
    const i=ultimo++
    nuevos.push({...n,nivel:21+Math.floor(i/99),posicion:1+i%99})
  }
  if(unir) {
    const b=operacion
    const x=Math.min(a.x,b.x),z=Math.min(a.z,b.z)
    alta({...a,x,z,ancho:Math.max(a.x+a.ancho,b.x+b.ancho)-x,alto:Math.max(a.z+a.alto,b.z+b.alto)-z})
  } else {
    const medida=operacion==='x'?'ancho':'alto'
    const mitad={...a,[medida]:a[medida]/2}
    alta(mitad)
    alta({...mitad,[operacion]:a[operacion]+mitad[medida]})
  }
  if(ultimo>79*99) return null
  const resto=lista.filter(n=>claveNicho(n)!==claveNicho(a) && (!unir || claveNicho(n)!==claveNicho(operacion)))
  return {nichos:[...resto,...nuevos],ultimoNicho:ultimo,seleccion:claveNicho(nuevos[0]!)}
}

// Fusionar bordes coincidentes incluso si una cara linda con varios nichos.
export function divisores(lista:Nicho[],ancho:number,alto:number) {
  const lineas=new Map<string,{vertical:boolean;valor:number;rangos:[number,number][]}>()
  function lado(vertical:boolean,valor:number,inicio:number,fin:number) {
    if(igual(valor,0)||igual(valor,vertical?ancho:alto)) return
    const clave=String(vertical)+valor.toFixed(8)
    if(!lineas.has(clave)) lineas.set(clave,{vertical,valor,rangos:[]})
    lineas.get(clave)!.rangos.push([inicio,fin])
  }
  for(const n of lista) {
    for(const x of [n.x,n.x+n.ancho]) lado(true,x,n.z,n.z+n.alto)
    for(const z of [n.z,n.z+n.alto]) lado(false,z,n.x,n.x+n.ancho)
  }
  return [...lineas.values()].flatMap(({vertical,valor,rangos})=>{
    const unidos:[number,number][]=[]
    for(const r of rangos.sort((a,b)=>a[0]-b[0])) {
      const previo=unidos.at(-1)
      if(previo && previo[1]+EPS>=r[0]) previo[1]=Math.max(previo[1],r[1])
      else unidos.push(r)
    }
    return unidos.map(([a,b])=>vertical ? {x:valor,z:(a+b)/2,ancho:0,alto:b-a} : {x:(a+b)/2,z:valor,ancho:b-a,alto:0})
  })
}
