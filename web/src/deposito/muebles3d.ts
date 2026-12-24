import { equipos, apoyo, espesor, type Accesorio } from './estaciones'
import { divisores } from './nichos'
import { accesoDe } from './acceso'
import type { Estanteria } from './modelo'
import { aPlano, estructuraDe, nivelesDibujados, type Caja, type Ubicacion3D } from './escena'
import { conCajones, ficha } from './mobiliario'

export interface Parte extends Caja { color: string; id: string; codigo?: string }
const blanco = '#f6f5ef'
const acero = '#363e46'
const grafito = '#12161e'
const tablero = '#d8d9d2'

function parte(e: Estanteria, caja: Caja, color: string): Parte {
  return { ...caja, id: e.id, color }
}

function constructor(e: Estanteria) {
  return (x: number, y: number, z: number, ancho: number, profundidad: number, alto: number, color: string): Parte =>
    parte(e, { ...aPlano(e, x, y), z, ancho, profundidad, alto, rotacion: e.rotacion }, color)
}

function rack(e: Estanteria) {
  const { tablas, parantes, frente } = estructuraDe(e)
  // Retirar las tablas de las caras exteriores de los parantes y de la marca frontal.
  const margen=Math.min(.002,e.ancho/100,e.profundidad/100,e.alto/100)
  const estructura = [...tablas.map(c => parte(e, {...c,ancho:c.ancho-2*Math.min(margen,c.ancho/100),
    profundidad:c.profundidad-2*margen,alto:c.alto-Math.min(margen,c.alto/10)}, tablero)), ...parantes.map(c => parte(e, c, '#a2acb2')), parte(e, frente, acero)]
  if (e.distribucion?.tramos) {
    const pieza = constructor(e)
    for (const n of nivelesDibujados(e)) for (const c of n.espacios.slice(1)) {
      const grosor = Math.min(frente.profundidad,c.anchoDibujo/8)
      estructura.push(pieza(c.x-c.anchoDibujo/2,0,n.z+n.altoDibujo/2,grosor,e.profundidad,n.altoDibujo,acero))
    }
  }
  if (accesoDe(e)) estructura.push(parte(e, { ...frente, ...aPlano(e, 0, (frente.profundidad - e.profundidad) / 2) }, '#1656aa'))
  return estructura
}

function equipo3d(e:Estanteria,a:Accesorio) {
  const centro={...aPlano(e,a.x,a.y),rotacion:e.rotacion+a.rotacion}
  const base=apoyo(e,a)
  const partes:Parte[]=[]
  function bloque(y:number,z:number,w:number,d:number,h:number,color:string) {
    partes.push(parte(e,{...aPlano(centro,0,y*a.profundidad),rotacion:centro.rotacion,
      z:base+z*a.alto,ancho:w*a.ancho,profundidad:d*a.profundidad,alto:h*a.alto},color))
  }
  const color=equipos[a.tipo][3]
  switch(a.tipo) {
    case 'Monitor':
      bloque(0,.04,.55,1,.08,acero)
      bloque(0,.18,.12,.22,.2,acero)
      bloque(0,.64,1,.22,.72,color)
      bloque(.12,.64,.92,.02,.62,'#75bad8')
      break
    case 'Lector':
      bloque(0,.08,1,1,.16,acero)
      bloque(0,.45,.4,.33,.58,color)
      bloque(0,.87,.85,.85,.26,color)
      bloque(.45,.87,.68,.05,.1,'#ef573d')
      break
    case 'Impresora':
      bloque(-.003,.4,1,.994,.8,color)
      bloque(0,.9,.83,.65,.2,blanco)
      bloque(.497,.4,.76,.006,.15,grafito)
      break
    default:
      bloque(0,.49,1,1,.98,color)
      bloque(0,.99,a.tipo==='Computadora'?.8:.18,1,.02,a.tipo==='Caja'?'#ead4a1':acero)
  }
  return partes
}

function mesa(e: Estanteria) {
  if (e.mueble?.tipo !== 'Mesa') throw new Error('Configuración de mesa inválida')
  const { ancho: a, alto: h, profundidad: p } = e
  const pieza = constructor(e)
  const t = espesor(e)
  const relieve = e.mueble.superficie==='Lisa'?0:t*.06
  const partes = [
    pieza(0, 0, h - (t + relieve) / 2, a, p, t - relieve, e.mueble.colorSuperficie),
    pieza(0, 0, h - t * 1.5, a, p, t, acero),

  ]
  for (const sx of [-1, 1]) for (const sy of [-1, 1]) {
    partes.push(pieza(sx * (a / 2 - t), sy * (p / 2 - t), (h - 2 * t) / 2, t, t, h - 2 * t, acero))
  }
  if (!e.mueble.superficie || e.mueble.superficie==='Tapizada')
    partes.push(pieza(0,0,h-t*.03,t*.65,p,t*.06,blanco))
  if (e.mueble.superficie==='Madera')
    for(let i=1;i<=5;i++) partes.push(pieza(0,p*(i/6-.5),h-t*.03,a,t*.15,t*.06,'#855735'))
  if (e.mueble.estanteSuperior) {
    partes.push(pieza(0,-p/4,h+.6-t/2,a,p/2,t,tablero))
    for(const sx of [-1,1]) partes.push(pieza(sx*(a/2-t),-p/2+t,h+(.6-t)/2,t,t,.6-t,acero))
  }
  for(const equipo of e.mueble.accesorios??[]) partes.push(...equipo3d(e,equipo))
  if (e.mueble.estanteInferior) partes.push(pieza(0, 0, h * .19, a - t, p - t, t, tablero))
  return partes
}

function nichos(e: Estanteria) {
  const pieza = constructor(e)
  const { ancho: a, alto: h, profundidad: p } = e
  const niveles = nivelesDibujados(e)
  const t = Math.min(.018, a / (e.posicionesPorNivel * 6), p / 6, h / (e.niveles * 6))
  const partes = [
    pieza(0, 0, h - t / 2, a, p, t, blanco),
    pieza(0, -p / 2 + t / 8, h / 2, a, t / 4, h, '#d8d7cf'),
  ]
  for (const sx of [-1, 1]) partes.push(pieza(sx * (a - t) / 2, 0, h / 2, t, p, h, blanco))
  if (e.distribucion?.nichos) {
    const lista=e.distribucion.nichos
    const espesor=Math.min(t,...lista.map(n=>Math.min(n.ancho,n.alto)/600))
    partes.push(pieza(0,0,espesor/2,a,p,espesor,blanco))
    for(const s of divisores(lista,a*100,h*100)) {
      partes.push(pieza(s.x/100-a/2,0,s.z/100,s.ancho/100 || espesor,p,s.alto/100 || espesor,blanco))
    }
    return partes
  }
  for (const n of niveles) {
    const espesor = Math.min(t, n.altoDibujo / 6)
    partes.push(pieza(0, -t/10, n.z + espesor / 2, a, p-t/5, espesor, blanco))
    for (const [i, c] of n.espacios.entries()) {
      const pared = Math.min(t, c.anchoDibujo / 4)
      if (i > 0) {
        const x = c.x - c.anchoDibujo / 2
        partes.push(pieza(x, 0, n.z + n.altoDibujo / 2, pared, p, n.altoDibujo, blanco))
      }
      if (c.altoDibujo < n.altoDibujo - espesor)
        partes.push(pieza(c.x, 0, n.z + c.altoDibujo + espesor / 2, c.anchoDibujo, p, espesor, blanco))
      partes.push(pieza(c.x, p / 2 - t / 10, n.z + espesor / 2, c.anchoDibujo * .24, t / 5, espesor * .7, acero))
    }
  }
  return partes
}

const geometria = { metal: rack, mesa, nichos }
export const partesDe = (e: Estanteria) => geometria[ficha(e).estructura](e)

// El frente acanalado es decorativo. Siempre selecciona la ubicación del nicho.
export function frenteCajon(e: Estanteria, u: Ubicacion3D): Parte[] {
  if (!conCajones(e)) return []
  const relieve = Math.min(.008, e.profundidad * .02)
  const frente = (x: number, z: number, ancho: number, alto: number, color: string): Parte => ({
    ...aPlano(u, x * u.ancho, u.profundidad / 2 + relieve / 2), z: u.z + z * u.alto,
    rotacion: e.rotacion, ancho: ancho * u.ancho, profundidad: relieve, alto: alto * u.alto,
    id: e.id, codigo: u.codigo, color,
  })
  const detalles = [frente(0, .43, 1, .09, acero), frente(0, .27, .34, .1, '#969b99')]
  for (let i = -2; i <= 2; i++) detalles.push(frente(i * .18, -.13, .085, .48, grafito))
  return detalles
}
