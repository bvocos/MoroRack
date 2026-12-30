import { huecos, claveDestino, type Contenedor } from './contenedores'
import { accesoDe, regionesDe, type Cara } from './acceso'
import { almacena, conCajones, ficha } from './mobiliario'
import { tramosDe } from './modulosRack'
import { codigoEstanteria, codigoUbicacion, type Documento, type Estanteria, type Punto } from './modelo'

/**
 * La geometría de la vista 3D, sacada del mismo documento que dibuja el 2D: no se modela nada a mano. En el 3D, el X del
 * plano es X, el Y del plano es Z y la altura es Y. Vale lo mismo que en el 2D: cada pieza se ubica por su centro y su
 * giro, y el frente de una estantería es su lado +Y local (la línea gruesa del 2D).
 */

/** El giro del plano (horario visto desde arriba, con Y hacia abajo) como rotación de Three.js alrededor de Y. */
export const giroTres = (grados: number) => (-grados * Math.PI) / 180

/** Hacia dónde mira el frente, en el plano. Es la normal de la línea gruesa del 2D. */
export function frente(grados: number): Punto {
  const a = (grados * Math.PI) / 180
  return { x: limpio(-Math.sin(a)), y: limpio(Math.cos(a)) }
}

const limpio = (v: number) => (Math.abs(v) < 1e-12 ? 0 : v)

/** Un punto local de la pieza (dx sobre el frente, dy hacia el frente) en metros del plano. */
export function aPlano(p: { x: number; y: number; rotacion: number }, dx: number, dy: number): Punto {
  const a = (p.rotacion * Math.PI) / 180
  const [cos, sin] = [Math.cos(a), Math.sin(a)]
  return { x: p.x + dx * cos - dy * sin, y: p.y + dx * sin + dy * cos }
}

/** Grosor de tablas y parantes, en metros. */
export const TABLA = 0.03
export const PARANTE = 0.05

export interface Caja {
  /** Centro en metros: x e y del plano, z = altura. */
  x: number
  y: number
  z: number
  ancho: number
  profundidad: number
  alto: number
  rotacion: number
}

export interface Ubicacion3D extends Caja {
  contenedor?: Contenedor
  padre?: string
  ocupado?: boolean
  cara?: Cara
  codigo: string
  estanteriaId: string
  tramo?: number
  nivel: number
  posicion: number
}

// La tabla ocupa parte del espacio dibujado, nunca modifica el dato medido.
const grosor = (h: number) => Math.min(TABLA, h * 0.08)

export function nivelesDibujados(e: Estanteria) {
  return tramosDe(e).flatMap(t => {
    const niveles = t.niveles
  const usado = niveles.reduce((s, n) => s + n.altoDibujo, 0)
  const reserva = e.distribucion?.tramos ? 0 : Math.min(2 * TABLA, Math.max(0, e.alto - usado) / niveles.length)
  return niveles.map((n, i) => ({ ...n, indice:t.indice, tramo:t,
    espacios:n.espacios.map(c=>({...c,x:c.x+t.x})), z: n.z + i * reserva, altoDibujo: n.altoDibujo + reserva }))
  })
}

export function ubicaciones3D(e: Estanteria): Ubicacion3D[] {
  if (!almacena(e)) return []
  if (e.distribucion?.nichos) return e.distribucion.nichos.map(n => {
    const profundidad = Math.min(.008,e.profundidad*.02)
    return { ...aPlano(e,(n.x+n.ancho/2)/100-e.ancho/2,(profundidad-e.profundidad)/2),
      z:(n.z+n.alto/2)/100, ancho:n.ancho*.0099, alto:n.alto*.0099, profundidad,
      rotacion:e.rotacion, estanteriaId:e.id, nivel:n.nivel, posicion:n.posicion,
      codigo:codigoUbicacion(e,n.nivel,n.posicion) }
  })
  const nicho = ficha(e).estructura === 'nichos'
  const vacio = nicho && !conCajones(e)
  const fondo = vacio ? Math.min(.008, e.profundidad * .02) : e.profundidad * (nicho ? .86 : .74)
  const regiones = regionesDe(e)
  const doble = accesoDe(e)
  return nivelesDibujados(e).flatMap(n => n.espacios.flatMap((p, i) => regiones(n.nivel, n.indice*100+i+1).map(r => {
    const centro = aPlano(e, p.x, doble ? r.centroY : vacio ? (fondo - e.profundidad) / 2 : e.profundidad * (nicho ? .04 : .08))
    const alto = Math.min(p.altoDibujo, n.altoDibujo - 2 * grosor(n.altoDibujo)) * (nicho && !vacio ? .85 : 1)
    return {
      ...(doble ? { cara: r.cara } : {}), codigo: codigoUbicacion(e, n.nivel, n.indice*100+i+1, r.segunda), ...(e.distribucion?.tramos ? {tramo:n.indice+1} : {}), estanteriaId: e.id, nivel: n.nivel, posicion: i + 1,
      ...centro, z: n.z + grosor(n.altoDibujo) + alto / 2,
      ancho: p.anchoDibujo * (vacio ? .99 : .86), profundidad: doble ? r.cm / 100 * .74 : fondo, alto, rotacion: e.rotacion,
    }
  })))
}

export function estructuraDe(e: Estanteria): { tablas: Caja[]; parantes: Caja[]; fondo: Caja; frente: Caja } {
  const niveles = nivelesDibujados(e)
  const tabla = (z: number, alto: number) => ({
    x: e.x, y: e.y, z: z + alto / 2, ancho: e.ancho, profundidad: e.profundidad, alto, rotacion: e.rotacion,
  })
  const tablas = niveles.map(n => ({ ...tabla(n.z, grosor(n.altoDibujo)),
    ...aPlano(e,n.tramo.x,0), ancho:n.tramo.ancho }))
  const tapa = grosor(niveles.at(-1)!.altoDibujo)
  tablas.push(tabla(e.alto - tapa, tapa))
  const poste = Math.min(PARANTE, e.ancho / 4, e.profundidad / 4)
  const parantes = [[-1, -1], [1, -1], [1, 1], [-1, 1]].map(([sx, sy]) => {
    const p = aPlano(e, sx! * (e.ancho / 2 - poste / 2), sy! * (e.profundidad / 2 - poste / 2))
    return { x: p.x, y: p.y, z: e.alto / 2, ancho: poste, profundidad: poste, alto: e.alto, rotacion: e.rotacion }
  })
  for (const n of niveles) {
    if (n.nivel !== 1 || n.indice === 0) continue
    for (const sy of [-1,1]) parantes.push({ ...parantes[0]!, ...aPlano(e,n.tramo.x-n.tramo.ancho/2,sy*(e.profundidad-poste)/2) })
  }
  const atras = aPlano(e, 0, -e.profundidad / 2 + Math.min(0.01, e.profundidad / 2))
  const franja = Math.min(0.025, e.profundidad / 8)
  const altoFrente = Math.min(0.045, e.alto)
  const adelante = aPlano(e, 0, (e.profundidad - franja) / 2)
  return {
    tablas, parantes,
    fondo: { x: atras.x, y: atras.y, z: e.alto / 2, ancho: e.ancho, profundidad: Math.min(0.02, e.profundidad), alto: e.alto, rotacion: e.rotacion },
    // La marca del frente también queda dentro de la huella física.
    frente: { x: adelante.x, y: adelante.y, z: altoFrente / 2, ancho: e.ancho, profundidad: franja, alto: altoFrente, rotacion: e.rotacion },
  }
}

export interface Escena {
  ubicaciones: Ubicacion3D[]
  porCodigo: Map<string, Ubicacion3D>
  estanteriasPorPasillo: Map<number, Estanteria[]>
}

export function contenedoresPorMueble(d: Documento) {
  const porMueble = new Map<string,Contenedor[]>()
  for(const c of d.contenedores ?? []) {
    if(!c.destino) continue
    const id=c.destino.estanteriaId
    if(!porMueble.has(id)) porMueble.set(id,[])
    porMueble.get(id)!.push(c)
  }
  return porMueble
}

export function ubicacionesDeMueble(e: Estanteria, moviles?: Contenedor[]) {
  const lista=ubicaciones3D(e)
  if(!moviles?.length) return lista
  const espacios=new Map(huecos(e).map(h=>[claveDestino(h.destino),h]))
  const porCodigo=new Map(lista.map(u=>[u.codigo,u]))
  for(const c of moviles) {
    const h=espacios.get(claveDestino(c.destino))
    if(!h) continue
    const padre=porCodigo.get(h.codigo)
    if(!padre) continue
    const sentido=padre.cara==='B'?-1:1
    // Conservar el código del nicho en una superficie delgada detrás de las piezas.
    if(!padre.ocupado) {
      padre.ocupado=true
      padre.profundidad=Math.min(.002,h.fondo/1000)
      Object.assign(padre,aPlano(e,(h.x+h.ancho/2)/100-e.ancho/2,
        h.centroY/100-sentido*(h.fondo/200-padre.profundidad/2)))
    }
    const centro=aPlano(e,(h.x+c.x+c.ancho/2)/100-e.ancho/2,
      (h.centroY+sentido*(h.fondo-c.fondo)/2)/100)
    lista.push({...centro,z:(h.z+c.z+c.alto/2)/100,ancho:c.ancho/100,alto:c.alto/100,
      profundidad:c.fondo/100,rotacion:e.rotacion,codigo:c.codigo,contenedor:c,padre:h.codigo,
      nivel:padre.nivel,posicion:padre.posicion,estanteriaId:e.id,cara:padre.cara})
  }
  return lista
}

export function armarEscena(d: Documento): Escena {
  const porMueble=contenedoresPorMueble(d)
  return indexarEscena(d,d.estanterias.flatMap(e=>ubicacionesDeMueble(e,porMueble.get(e.id))))
}

export function indexarEscena(d: Documento, ubicaciones: Ubicacion3D[]): Escena {
  const porPasillo = new Map<number, Estanteria[]>()
  for (const e of d.estanterias) {
    porPasillo.set(e.pasillo, [...(porPasillo.get(e.pasillo) ?? []), e])
    const b = accesoDe(e)?.pasilloB
    if (b && b !== e.pasillo) porPasillo.set(b, [...(porPasillo.get(b) ?? []), e])
  }
  return { ubicaciones, porCodigo: new Map(ubicaciones.map((u) => [u.codigo, u])), estanteriasPorPasillo: porPasillo }
}

export type Encontrado =
  | { tipo: 'ubicacion'; ubicacion: Ubicacion3D }
  | { tipo: 'estanteria'; estanteria: Estanteria }
  | { tipo: 'zona'; zona: Documento['zonas'][number] }

/** Lo escrito o escaneado: una ubicación, una estantería (P01-E02) o una zona. Sin distinguir mayúsculas. */
export function buscar(d: Documento, escena: Escena, texto: string): Encontrado | null {
  const codigo = texto.trim().toUpperCase()
  if (!codigo) return null
  const ubicacion = escena.porCodigo.get(codigo)
  if (ubicacion) return { tipo: 'ubicacion', ubicacion }
  const estanteria = d.estanterias.find((e) => codigoEstanteria(e) === codigo)
  if (estanteria) return { tipo: 'estanteria', estanteria }
  const zona = d.zonas.find((z) => z.codigo.toUpperCase() === codigo)
  return zona ? { tipo: 'zona', zona } : null
}

/**
 * Desde dónde mirar un pasillo: parado en una punta, a la altura de los ojos, mirando a lo largo. El largo del pasillo
 * es el lado más largo de lo que ocupan sus estanterías.
 */
export function vistaDePasillo(estanterias: Estanteria[]): { ojo: { x: number; y: number; z: number }; mira: { x: number; y: number; z: number } } | null {
  if (!estanterias.length) return null
  const xs = estanterias.map((e) => e.x)
  const ys = estanterias.map((e) => e.y)
  const [minX, maxX, minY, maxY] = [Math.min(...xs), Math.max(...xs), Math.min(...ys), Math.max(...ys)]
  const centro = { x: (minX + maxX) / 2, y: (minY + maxY) / 2 }
  const alto = Math.max(...estanterias.map((e) => e.alto))
  const aLoLargoDeX = maxX - minX >= maxY - minY
  const largo = Math.max(aLoLargoDeX ? maxX - minX : maxY - minY, 2)
  const atras = largo / 2 + 3
  const ojo = aLoLargoDeX ? { x: centro.x - atras, y: centro.y } : { x: centro.x, y: centro.y + atras }
  return { ojo: { ...ojo, z: Math.min(1.7, alto + 0.5) }, mira: { ...centro, z: Math.min(1.1, alto / 2) } }
}

// ——— El depósito: piso, paredes y cámaras ———

/** Paredes bajas sobre el contorno: marcan la forma sin tapar las estanterías. */
export const ALTO_PARED = 1
export const GROSOR_PARED = 0.1

/** Una caja por pared, centrada sobre la línea del contorno. */
export function paredesDe(forma: Punto[], alto = ALTO_PARED): Caja[] {
  return forma.map((p, i) => {
    const q = forma[(i + 1) % forma.length]!
    const largo = Math.hypot(q.x - p.x, q.y - p.y)
    return {
      x: (p.x + q.x) / 2, y: (p.y + q.y) / 2, z: alto / 2, alto, profundidad: GROSOR_PARED,
      // Un poco más largas: así cierran las esquinas.
      ancho: largo + GROSOR_PARED, rotacion: (Math.atan2(q.y - p.y, q.x - p.x) * 180) / Math.PI,
    }
  })
}

/**
 * Las líneas de la grilla de un metro que caen dentro de la forma (no sobre el patio). Cada tramo es [x1, y1, x2, y2].
 * Las líneas se corren una nada para no pasar justo por un punto del contorno.
 */
export function grillaDentro(forma: Punto[], paso = 1, huecos: Punto[][] = []): number[][] {
  const tramos: number[][] = []
  const xs = forma.map((p) => p.x)
  const ys = forma.map((p) => p.y)
  const cortes = (valor: number, eje: 'x' | 'y') => {
    const otro = eje === 'x' ? 'y' : 'x'
    const lista: number[] = []
    for (const anillo of [forma, ...huecos]) for (let i = 0; i < anillo.length; i++) {
      const [a, b] = [anillo[i]!, anillo[(i + 1) % anillo.length]!]
      if ((a[eje] - valor) * (b[eje] - valor) < 0) lista.push(a[otro] + ((valor - a[eje]) / (b[eje] - a[eje])) * (b[otro] - a[otro]))
    }
    return lista.sort((m, n) => m - n)
  }
  for (const [eje, minimo, maximo] of [['x', Math.min(...xs), Math.max(...xs)], ['y', Math.min(...ys), Math.max(...ys)]] as const)
    for (let v = Math.ceil(minimo / paso) * paso; v <= maximo + 1e-9; v += paso) {
      const c = cortes(v + 1e-7, eje)
      for (let k = 0; k + 1 < c.length; k += 2)
        tramos.push(eje === 'x' ? [v, c[k]!, v, c[k + 1]!] : [c[k]!, v, c[k + 1]!, v])
    }
  return tramos
}

export interface Punto3 { x: number; y: number; z: number }

/**
 * Desde dónde mirar para la vista general: un poco de costado y desde arriba, con el lado largo del depósito a lo
 * ancho de la pantalla (en un celular vertical, a lo alto). Es la dirección desde el centro hacia la cámara.
 */
export function direccionGeneral(ancho: number, largo: number, aspecto: number): Punto3 {
  const largoEnX = ancho >= largo
  // Con la pantalla apaisada, el lado largo va a lo ancho: se mira de frente a él. Con la pantalla vertical, a lo largo.
  const deFrenteAlLargo = aspecto >= 1
  const desdeElSur = largoEnX === deFrenteAlLargo
  // Un poco de costado para que se vea en 3D; en vertical menos, así el depósito usa el alto de la pantalla.
  const giro = ((deFrenteAlLargo ? 25 : 10) * Math.PI) / 180
  const elevacion = ((deFrenteAlLargo ? 48 : 58) * Math.PI) / 180
  const [hx, hy] = desdeElSur ? [-Math.sin(giro), Math.cos(giro)] : [-Math.cos(giro), -Math.sin(giro)]
  return { x: hx * Math.cos(elevacion), y: hy * Math.cos(elevacion), z: Math.sin(elevacion) }
}

/** Mirando justo desde arriba, con el norte arriba como en el 2D. */
export const DESDE_ARRIBA: Punto3 = { x: 0, y: 1e-4, z: 1 }

const resta = (a: Punto3, b: Punto3): Punto3 => ({ x: a.x - b.x, y: a.y - b.y, z: a.z - b.z })
const punto = (a: Punto3, b: Punto3) => a.x * b.x + a.y * b.y + a.z * b.z
const vectorial = (a: Punto3, b: Punto3): Punto3 => ({ x: a.y * b.z - a.z * b.y, y: a.z * b.x - a.x * b.z, z: a.x * b.y - a.y * b.x })
const unitario = (a: Punto3): Punto3 => { const l = Math.hypot(a.x, a.y, a.z) || 1; return { x: a.x / l, y: a.y / l, z: a.z / l } }

/** Los ejes de la pantalla para una cámara que mira en contra de `direccion`. */
export function ejesDeCamara(direccion: Punto3): { derecha: Punto3; arriba: Punto3; atras: Punto3 } {
  const atras = unitario(direccion)
  const adelante = { x: -atras.x, y: -atras.y, z: -atras.z }
  // Mirando casi vertical, «arriba» en la pantalla es el norte (Y negativo del plano).
  const guia = Math.abs(atras.z) > 0.99 ? { x: 0, y: -1, z: 0 } : { x: 0, y: 0, z: 1 }
  const derecha = unitario(vectorial(adelante, guia))
  return { derecha, arriba: vectorial(derecha, adelante), atras }
}

/**
 * Dónde poner la cámara para que todos los puntos entren en pantalla, mirando en contra de `direccion`. Sirve igual para
 * un depósito angosto y largo en un celular vertical: se mira cada punto, no un círculo que lo envuelve.
 */
export function encuadre(puntos: Punto3[], direccion: Punto3, fovVertical: number, aspecto: number, margen = 1.08): { ojo: Punto3; mira: Punto3 } {
  const [xs, ys, zs] = [puntos.map((p) => p.x), puntos.map((p) => p.y), puntos.map((p) => p.z)]
  const mira = { x: (Math.min(...xs) + Math.max(...xs)) / 2, y: (Math.min(...ys) + Math.max(...ys)) / 2, z: (Math.min(...zs) + Math.max(...zs)) / 2 }
  const { derecha, arriba, atras } = ejesDeCamara(direccion)
  const tanV = Math.tan(((fovVertical / 2) * Math.PI) / 180) / margen
  const tanH = tanV * aspecto
  let distancia = 0.5
  for (const p of puntos) {
    const v = resta(p, mira)
    distancia = Math.max(distancia, punto(v, atras) + Math.max(Math.abs(punto(v, derecha)) / tanH, Math.abs(punto(v, arriba)) / tanV))
  }
  return { ojo: { x: mira.x + atras.x * distancia, y: mira.y + atras.y * distancia, z: mira.z + atras.z * distancia }, mira }
}

/** Lo que tiene que entrar en cuadro: la forma, del piso hasta lo más alto que haya. */
export function puntosDelDeposito(d: Documento, forma: Punto[]): Punto3[] {
  const alto = Math.max(ALTO_PARED, ...d.estanterias.map((e) => e.alto))
  return forma.flatMap((p) => [{ ...p, z: 0 }, { ...p, z: alto }])
}
