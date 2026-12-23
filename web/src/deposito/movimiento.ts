import type { Punto } from './modelo'
import { avanzar, diferencia, EPS, producto, type Espacio, type Pared } from './perimetro'

export const AJUSTE_METROS = 0.12
type Banda = Espacio['bandas'][number]
type Recta = { n: Punto; valor: number; banda: Banda }
export type Guia = Pick<Pared, 'a' | 'b'>
export type PreviaMovimiento = Punto & { id: string; guias: Guia[]; grupo?: Map<string,Punto> }

// Intervalo de tiempo en que el rectángulo penetraría cada segmento.
// No depende de la velocidad del mouse ni del intervalo entre eventos.
function choque(banda: Banda, p: Punto, delta: Punto) {
  let entrada = -Infinity, salida = Infinity
  let normal = banda.pared.normal
  for (const { n, min, max } of banda.ejes) {
    const d = producto(delta,n), v = producto(p,n)
    if (Math.abs(d) < EPS) {
      if (v <= min + EPS || v >= max - EPS) return null
      continue
    }
    const a = ((d > 0 ? min : max) - v) / d
    const b = ((d > 0 ? max : min) - v) / d
    if (a > entrada) { entrada = a; normal = n }
    salida = Math.min(salida,b)
  }
  if (salida <= Math.max(0,entrada) + 1e-12 || entrada >= 1) return null
  return { t: Math.max(0,entrada), normal }
}

function barrer(s: Espacio, p: Punto, destino: Punto, deslizar: boolean): Punto {
  let d = diferencia(destino,p)
  for (let i = 0; i < 5; i++) {
    let primero: ReturnType<typeof choque> = null
    for (const b of s.bandas) {
      const c = choque(b,p,d)
      if (c && (!primero || c.t < primero.t)) primero = c
    }
    if (!primero) {
      const fin = avanzar(p,d,1)
      return s.valida(fin) ? fin : p
    }
    const { t, normal } = primero
    const contacto = avanzar(p,d,t)
    if (!s.valida(contacto)) return p
    if (!deslizar) return contacto
    p = contacto
    const resto = avanzar(d,d,-t)
    d = avanzar(resto,normal,-producto(resto,normal))
    if (Math.hypot(d.x,d.y) < EPS) break
  }
  return p
}

function interseccion(a: Recta,b: Recta) {
  const det = a.n.x*b.n.y - b.n.x*a.n.y
  if (Math.abs(det) < 1e-12) return null
  return { x: (a.valor*b.n.y-b.valor*a.n.y)/det, y: (a.n.x*b.valor-b.n.x*a.valor)/det }
}

function contacto(r: Recta,p: Punto) {
  return r.banda.ejes.every(({n,min,max}) => producto(p,n) >= min-EPS && producto(p,n) <= max+EPS)
}

function rectas(s: Espacio, p: Punto, distancia: number) {
  const lista: Recta[] = []
  for (const banda of s.bandas) {
    for (const {n,min,max} of banda.ejes) for (const valor of [min,max]) {
      if (Math.abs(valor-producto(p,n)) <= distancia) lista.push({ n,valor,banda })
    }
  }
  return lista
}

const distancia = (p: Punto,q: Punto) => Math.hypot(p.x-q.x,p.y-q.y)
const proyectar = (r: Recta,p: Punto) => avanzar(p,r.n,r.valor-producto(r.n,p))

// Solo al crear. Si el centro visible está fuera, buscar una posición sobre
// los bordes o vértices de la región de centros admisibles.
export function ubicar(s: Espacio,p: Punto) {
  if (s.valida(p)) return p
  const lineas = rectas(s,p,Infinity).sort((a,b) => distancia(proyectar(a,p),p)-distancia(proyectar(b,p),p))
  for (const r of lineas) {
    const q = proyectar(r,p)
    if (contacto(r,q) && s.valida(q)) return q
  }
  for (let i = 0; i < lineas.length; i++) for (let j = 0; j < i; j++) {
    const a = lineas[i]!, b = lineas[j]!
    const q = interseccion(a,b)
    if (q && contacto(a,q) && contacto(b,q) && s.valida(q)) return q
  }
  return null
}

export function mover(s: Espacio, desde: Punto, destino: Punto, tolerancia = AJUSTE_METROS, deslizar = true) {
  const guias: Guia[] = []
  // Para recuperar un registro antiguo solo se acepta un destino válido.
  if (!s.valida(desde)) return { punto: s.valida(destino) ? destino : desde, guias }
  const punto = barrer(s,desde,destino,deslizar)
  if (tolerancia <= 0) return { punto, guias }
  const cerca = rectas(s,punto,tolerancia + EPS).filter(r => !r.banda.mueble)
  cerca.sort((a,b) => distancia(proyectar(a,punto),punto)-distancia(proyectar(b,punto),punto))
  const accesible = (q: Punto) => s.valida(q) && distancia(barrer(s,punto,q,false),q) < EPS
  for (const r of cerca) {
    const q = proyectar(r,punto)
    if (!contacto(r,q) || !accesible(q)) continue
    guias.push(r.banda.pared)
    for (const otra of cerca) {
      if (otra.banda === r.banda) continue
      const esquina = interseccion(r,otra)
      if (esquina && distancia(esquina,q) <= tolerancia+EPS && contacto(r,esquina) && contacto(otra,esquina) && accesible(esquina)) {
        guias.push(otra.banda.pared)
        return { punto: esquina, guias }
      }
    }
    return { punto: q, guias }
  }
  return { punto, guias }
}
