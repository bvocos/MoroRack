import { describe, expect, it } from 'vitest'
import {
  area, errorContorno, escribirPuntos, formaDelPlano, ladosQueSeCruzan, largosDeParedes, leerPuntos, limites, partirLado, superficieFuera,
} from './contorno'
import { CONTORNO_EMPIRE, contornoEmpire, planoEjemplo } from './ejemplo'
import { avisos, esquinas, fueraDelPlano, type Estanteria, type Rectangulo } from './modelo'

const empire = contornoEmpire()
const plano = { ancho: 8.7, largo: 20.1, contorno: empire }
const estante = (x: number, y: number, rotacion: number, ancho = 1.5): Rectangulo => ({ x, y, ancho, largo: 0.5, rotacion })

describe('contorno', () => {
  it('pegar acepta coma o punto decimal, punto y coma o tabulador, y avisa las líneas que no entiende', () => {
    expect(empire).toHaveLength(14)
    expect(empire[3]).toEqual({ x: 5.95, y: 2.25 })
    expect(leerPuntos('6.90;0\n\n  5,95 ; 2,25  \n1\t2\n').puntos).toEqual([{ x: 6.9, y: 0 }, { x: 5.95, y: 2.25 }, { x: 1, y: 2 }])
    const mal = leerPuntos('0; 0\n6,90 0\nx; 3\n1; 2; 3')
    expect(mal.puntos).toHaveLength(1)
    expect(mal.errores.map((e) => e.linea)).toEqual([2, 3, 4])
    // Ida y vuelta: lo que se copia de la tabla se puede volver a pegar.
    expect(leerPuntos(escribirPuntos(empire)).puntos).toEqual(empire)
    expect(escribirPuntos(empire).split('\n')[1]).toBe('6,9; 0')
  })

  it('el contorno cóncavo de Empire es válido y define ancho y largo', () => {
    expect(errorContorno(empire)).toBeNull()
    expect(limites(empire)).toEqual({ ancho: 8.7, largo: 20.1 })
    // 6,9 × 20,1 + el saliente (1,8 × 3,05) − la escalera (5 × 2,55) − el patio (0,95 × 3,95 y el triángulo de la diagonal).
    expect(Math.abs(area(empire))).toBeCloseTo(6.9 * 20.1 + 1.8 * 3.05 - 5 * 2.55 - (0.95 * 3.95 - (0.95 * 0.25) / 2), 3)
    expect(largosDeParedes(empire)[2]).toBeCloseTo(Math.hypot(0.95, 0.25))
  })

  it('una estantería con las cuatro esquinas adentro que atraviesa la escalera queda fuera', () => {
    // Vertical, de y = 2,8 a 6,8: una punta en la sala de arriba y la otra en la nave; el medio cruza la escalera.
    const cruzando = estante(2, 4.8, 90, 4)
    expect(esquinas(cruzando).every((p) => p.y < 3.55 || p.y > 6.1)).toBe(true)
    expect(fueraDelPlano(cruzando, plano)).toBe(true)
    expect(superficieFuera(esquinas(cruzando), empire)).toBeCloseTo(0.5 * 2.55, 3)
    // Lo mismo por el patio de la derecha.
    expect(fueraDelPlano(estante(6.4, 4, 90, 3), plano)).toBe(true)
  })

  it('apoyada en la pared, o en la esquina de un entrante, no cuenta como afuera', () => {
    expect(fueraDelPlano(estante(6.65, 10, 90), plano)).toBe(false) // contra la pared derecha
    expect(fueraDelPlano(estante(0.75, 0.25, 0), plano)).toBe(false) // en la esquina de arriba
    expect(fueraDelPlano(estante(2.5, 6.35, 0), plano)).toBe(false) // contra la escalera, del lado de la nave
    expect(fueraDelPlano(estante(5.25, 4.8, 90), plano)).toBe(false) // en el paso angosto, contra la pared de la escalera
    expect(fueraDelPlano(estante(5.245, 4.8, 90), plano)).toBe(true) // medio centímetro más y pisa la escalera
  })

  it('rechaza lados que se cruzan y avisa cuáles', () => {
    expect(ladosQueSeCruzan([{ x: 0, y: 0 }, { x: 4, y: 4 }, { x: 4, y: 0 }, { x: 0, y: 4 }])).toEqual([0, 2])
    expect(errorContorno([{ x: 0, y: 0 }, { x: 4, y: 4 }, { x: 4, y: 0 }, { x: 0, y: 4 }])).toBe('Los lados 1 y 3 del contorno se cruzan.')
    // Mover un punto de Empire al otro lado de la nave cruza las paredes.
    const roto = empire.map((p, i) => (i === 11 ? { x: 7.5, y: 6.1 } : p))
    expect(errorContorno(roto)).toMatch(/se cruzan/)
    expect(errorContorno([{ x: 0, y: 0 }, { x: 4, y: 0 }, { x: 4, y: 0 }])).toMatch(/son el mismo/)
    expect(errorContorno([{ x: 0, y: 0 }, { x: 4, y: 0 }])).toMatch(/de 3 a 100/)
    expect(errorContorno([{ x: -1, y: 0 }, { x: 4, y: 0 }, { x: 4, y: 4 }])).toMatch(/entre 0 y 500/)
  })

  it('agregar un punto parte el lado por la mitad', () => {
    const p = partirLado(empire, 0)
    expect(p).toHaveLength(15)
    expect(p[1]).toEqual({ x: 3.45, y: 0 })
    expect(errorContorno(p)).toBeNull()
  })

  it('un plano viejo, sin contorno, sigue siendo el rectángulo', () => {
    const viejo = { ancho: 10, largo: 6 }
    expect(formaDelPlano(viejo)).toEqual([{ x: 0, y: 0 }, { x: 10, y: 0 }, { x: 10, y: 6 }, { x: 0, y: 6 }])
    expect(formaDelPlano({ ...viejo, contorno: null })).toHaveLength(4)
    expect(fueraDelPlano(estante(9.8, 3, 0), viejo)).toBe(true)
    expect(fueraDelPlano(estante(9.25, 3, 0), viejo)).toBe(false)
  })

  it('el plano de ejemplo usa el contorno de Empire y todo entra', () => {
    let n = 0
    const d = planoEjemplo(() => `id-${n++}`)
    expect(d.plano.contorno).toEqual(leerPuntos(CONTORNO_EMPIRE).puntos)
    expect(avisos(d)).toEqual([])
    // Y si una estantería se corre hacia el patio, aparece el aviso.
    const corrida = d.estanterias.find((e: Estanteria) => e.pasillo === 1 && e.numero === 4)!
    corrida.y = 2.5
    corrida.x = 5.6
    expect(avisos(d).map((a) => a.tipo)).toContain('fuera')
  })
})
