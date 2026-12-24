import { errorMesa } from './estaciones'
﻿import { errorAcceso } from './acceso'
import { adentro, errorContorno, formaDelPlano, seTocan } from './contorno'
import { penetracion, rectanguloDe, esquinas } from './huellas'
import type { Estanteria } from './modelo'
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
    mueble: false,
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
// Solo muebles raíz apoyados en el piso. Una banda convexa por sólido.
export function espacioMueble(d: Documento, e: Estanteria) {
  const s = preparar(perimetro(d.plano),e)
  const propia = esquinas(rectanguloDe(e))
  const anterior = d.estanterias.find(a => a.id === e.id)
  for (const otro of d.estanterias) {
    if (otro.id === e.id) continue
    const r = rectanguloDe(otro)
    const margen = anterior ? penetracion(rectanguloDe(anterior),r) : 0
    const vertices = esquinas(r)
    const lados = paredes(vertices)
    const ejes = [...lados.slice(0,2), ...paredes(propia).slice(0,2)].map(({normal:n}) => {
      const radio = Math.max(...propia.map(p => producto(diferencia(p,e),n)))
      const proy = vertices.map(p => producto(p,n))
      return { n, min: Math.min(...proy)-radio+margen, max: Math.max(...proy)+radio-margen }
    })
    s.bandas.push({ mueble:true, pared:lados[0]!, ejes })
  }
  return s
}

export type Espacio = ReturnType<typeof preparar>

export function invalidos<T extends Huella>(plano: Planta, muebles: T[]) {
  const planta = perimetro(plano)
  return muebles.filter(e => !preparar(planta,e).valida(e))
}

// El borrador permite maniobrar. Al guardar se compara con la versión persistida.
export function errorCambio(antes: Documento, despues: Documento, maniobra = false) {
  const p = despues.plano
  const error = (p.contorno && errorContorno(p.contorno)) || errorHuecos(p)
  if (error) return error
  const limites = (p: Planta) => JSON.stringify([p.ancho,p.largo,p.contorno,p.exclusiones])
  const cambioPlano = limites(antes.plano) !== limites(p)
  const anteriores = new Map(antes.estanterias.map(e => [e.id,e]))
  const planta = perimetro(p)
  for (const e of despues.estanterias) {
    const problema = errorAcceso(e) || errorMesa(e)
    if (problema) return problema
    const a = anteriores.get(e.id)
    const igual = a && a.x === e.x && a.y === e.y && a.rotacion === e.rotacion &&
      a.ancho === e.ancho && a.profundidad === e.profundidad
    if (maniobra || (igual && !cambioPlano)) continue
    if (!igual) for (const b of despues.estanterias) {
      if (b.id === e.id) continue
      const previa = anteriores.get(b.id)
      const tolerada = a && previa ? penetracion(rectanguloDe(a),rectanguloDe(previa)) : 0
      if (penetracion(rectanguloDe(e),rectanguloDe(b)) > tolerada + EPS)
        return 'Los muebles se superponen. Revisá la posición o el giro.'
    }
    if (!preparar(planta,e).valida(e))
      return 'El mueble del pasillo ' + e.pasillo + ', número ' + e.numero + ' saldría del perímetro o invadiría un área excluida.'
  }
  return null
}
