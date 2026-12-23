import { limites, redondear } from './contorno'
import { normalizarGiro, type Documento, type Punto } from './modelo'

export type Giro = 90 | -90

// El eje Y crece hacia abajo. Tras girar, trasladar al nuevo origen.
function transformar(p: Punto, ancho: number, largo: number, giro: Giro): Punto {
  return giro === 90
    ? { x: largo - p.y, y: p.x }
    : { x: p.y, y: ancho - p.x }
}

export function girarContorno(puntos: Punto[], giro: Giro) {
  const { ancho, largo } = limites(puntos)
  return puntos.map(p => { const q = transformar(p, ancho, largo, giro); return { x: redondear(q.x), y: redondear(q.y) } })
}

export function girarDocumento(d: Documento, giro: Giro) {
  const { ancho, largo, contorno } = d.plano
  if (d.plano.exclusiones) d.plano.exclusiones = d.plano.exclusiones.map(h => h.map(p => transformar(p, ancho, largo, giro)))
  if (contorno?.length) {
    // Algunos contornos tienen margen en el origen. Usar los mismos
    // límites para la traslación del mobiliario y de las paredes.
    d.plano.contorno = girarContorno(contorno, giro)
    Object.assign(d.plano, limites(d.plano.contorno))
  } else {
    Object.assign(d.plano, { ancho: largo, largo: ancho })
  }
  for (const pieza of [...d.estanterias, ...d.sectores, ...d.zonas]) {
    const q = transformar(pieza, ancho, largo, giro)
    Object.assign(pieza, { x: +q.x.toFixed(12), y: +q.y.toFixed(12) })
    pieza.rotacion = normalizarGiro(pieza.rotacion + giro)
  }
}
