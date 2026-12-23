import { adentro, errorContorno, formaDelPlano, seTocan } from './contorno'
import type { DatosPlano, Documento, Punto } from './modelo'

export type Planta = Pick<DatosPlano, 'ancho' | 'largo' | 'contorno' | 'exclusiones'>
export type Huella = Punto & { ancho: number; profundidad: number; rotacion: number }
export type Pared = { a: Punto; b: Punto; normal: Punto }
export const EPS = 1e-9
export const producto = (p: Punto, q: Punto) => p.x * q.x + p.y * q.y
export const diferencia = (p: Punto, q: Punto) => ({ x: p.x - q.x, y: p.y - q.y })
export const avanzar = (p: Punto, v: Punto, k: number) => ({ x: p.x + v.x * k, y: p.y + v.y * k })
export const perpendicular = (v: Punto) => ({ x: -v.y, y: v.x })

function paredes(anillo: Punto[]): Pared[] {
  return anillo.map((a,i) => {
    const b = anillo[(i + 1) % anillo.length]!
    const { x, y } = diferencia(b,a)
    const l = Math.hypot(x,y)
    return { a, b, normal: { x: -y/l, y: x/l } }
  })
}

export function perimetro(plano: Planta) {
  const exterior = formaDelPlano(plano)
  const huecos = plano.exclusiones ?? []
  const lados = [exterior,...huecos].flatMap(paredes)
  return { lados, interior: (p: Punto) => adentro(p, exterior) && !huecos.some(h => adentro(p,h)) }
}
export type Perimetro = ReturnType<typeof perimetro>

export function errorHuecos(plano: Planta) {
  if ((plano.exclusiones ?? []).reduce((n,h) => n + h.length,0) > 500)
    return 'Las exclusiones admiten hasta 500 puntos en total.'
  const anillos = [formaDelPlano(plano), ...(plano.exclusiones ?? [])]
  for (let i = 1; i < anillos.length; i++) {
    const h = anillos[i]!
    const error = errorContorno(h)
    if (error) return error
    for (let j = 0; j < i; j++) {
      const otro = anillos[j]!
      const limites = paredes(otro)
      const cruce = paredes(h).some(p => limites.some(q => seTocan(p.a,p.b,q.a,q.b)))
      if (cruce || adentro(h[0]!,otro) !== (j === 0) || (j > 0 && adentro(otro[0]!,h)))
        return 'Cada exclusión debe estar dentro del plano, sin tocar otras exclusiones ni las paredes.'
    }
  }
  return null
}

// Espacio de configuración: para cada segmento, proyectar sobre su normal
// y los dos ejes del mueble. Una traslación solo cambia el centro.
export function preparar(planta: Perimetro, e: Huella) {
  const rad = e.rotacion * Math.PI / 180
  const x = { x: Math.cos(rad), y: Math.sin(rad) }
  const y = perpendicular(x)
  const bandas = planta.lados.map(pared => ({
    pared,
    ejes: [pared.normal, x, y].map(n => {
      const radio = (Math.abs(producto(n,x))*e.ancho + Math.abs(producto(n,y))*e.profundidad)/2
      const a = producto(pared.a,n), b = producto(pared.b,n)
      return { n, min: Math.min(a,b)-radio, max: Math.max(a,b)+radio }
    }),
  }))
  // Si ninguna pared penetra el rectángulo abierto y el centro pertenece
  // al piso, toda la huella es válida. Incluye entrantes y huecos encerrados.
  function valida(p: Punto) {
    return planta.interior(p) && !bandas.some(b => b.ejes.every(({n,min,max}) => {
      const v = producto(p,n)
      return v > min + EPS && v < max - EPS
    }))
  }
  return { bandas, valida }
}
export type Espacio = ReturnType<typeof preparar>

export function invalidos<T extends Huella>(plano: Planta, muebles: T[]) {
  const planta = perimetro(plano)
  return muebles.filter(e => !preparar(planta,e).valida(e))
}

// Una pieza antigua fuera del plano puede quedar pendiente mientras se
// corrigen otras. Nunca aceptar una nueva infracción ni guardarla.
export function errorCambio(antes: Documento, despues: Documento) {
  const p = despues.plano
  const error = (p.contorno && errorContorno(p.contorno)) || errorHuecos(p)
  if (error) return error
  const limites = (p: Planta) => JSON.stringify([p.ancho,p.largo,p.contorno,p.exclusiones])
  const cambioPlano = limites(antes.plano) !== limites(p)
  const anteriores = new Map(antes.estanterias.map(e => [e.id,e]))
  const planta = perimetro(p)
  for (const e of despues.estanterias) {
    const a = anteriores.get(e.id)
    const igual = a && a.x === e.x && a.y === e.y && a.rotacion === e.rotacion &&
      a.ancho === e.ancho && a.profundidad === e.profundidad
    if (igual && !cambioPlano) continue
    if (!preparar(planta,e).valida(e))
      return 'El mueble del pasillo ' + e.pasillo + ', número ' + e.numero + ' saldría del perímetro o invadiría un área excluida.'
  }
  return null
}
