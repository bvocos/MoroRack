import { leerPuntos } from './contorno'
import { SECTORES_SUGERIDOS, ZONAS, type Documento, type Estanteria, type Punto, type TipoZona } from './modelo'

/**
 * El contorno del depósito de Empire, tal como se midió: entrantes por el patio (a la izquierda, entre la sala de arriba
 * y la nave) y por la escalera (a la derecha, arriba).
 */
export const CONTORNO_EMPIRE = `0; 0
6,90; 0
6,90; 2,00
5,95; 2,25
5,95; 5,95
6,90; 5,95
6,90; 17,05
8,70; 17,05
8,70; 20,10
0; 20,10
0; 6,10
5,00; 6,10
5,00; 3,55
0; 3,55`

export const contornoEmpire = (): Punto[] => leerPuntos(CONTORNO_EMPIRE).puntos

/**
 * Un depósito para probar el editor y la vista 3D, sobre el contorno de Empire. Sólo existe en desarrollo y sólo se carga
 * si alguien lo pide con el botón; no se guarda solo.
 */
export function planoEjemplo(nuevoId: () => string): Documento {
  const sector = (i: number, x: number, y: number, ancho: number, largo: number) => ({ id: nuevoId(), ...SECTORES_SUGERIDOS[i]!, x, y, ancho, largo, rotacion: 0 })
  const sectores = [
    sector(0, 2.95, 1.75, 5.7, 3.3), // Tenis: la sala de arriba
    sector(1, 1.1, 11.6, 2.0, 10.8), // Pádel: contra la pared izquierda de la nave
    sector(2, 3.45, 11.6, 2.1, 10.8), // Bolsos: la isla del medio
    sector(3, 5.8, 11.6, 2.0, 10.8), // Indumentaria: contra la pared derecha
  ]
  const estanterias: Estanteria[] = []
  const agregar = (pasillo: number, numero: number, x: number, y: number, rotacion: number, s: number, niveles = 5, posicionesPorNivel = 1) =>
    estanterias.push({ id: nuevoId(), pasillo, numero, x, y, rotacion, ancho: 1.5, profundidad: 0.5, alto: 2.2, niveles, posicionesPorNivel, sectorId: sectores[s]!.id })

  // Pasillo 1: contra la pared de arriba, mirando hacia la sala.
  for (let i = 0; i < 4; i++) agregar(1, i + 1, 0.75 + i * 1.5, 0.25, 0, 0)
  // Pasillo 2: contra la pared izquierda de la nave, mirando a la derecha (giro 270).
  for (let i = 0; i < 6; i++) agregar(2, i + 1, 0.25, 7 + i * 1.5, 270, 1, 5, 2)
  // Pasillo 3: la isla, lomo con lomo; los impares miran a la izquierda y los pares a la derecha.
  for (let i = 0; i < 5; i++) {
    agregar(3, i * 2 + 1, 3.2, 7.75 + i * 1.5, 90, 2, 4)
    agregar(3, i * 2 + 2, 3.7, 7.75 + i * 1.5, 270, 2, 4)
  }
  // Pasillo 4: contra la pared derecha, apoyadas en ella, mirando a la izquierda.
  for (let i = 0; i < 6; i++) agregar(4, i + 1, 6.65, 7 + i * 1.5, 90, 3)

  // El ejemplo no trae piso ni pallets: esos se agregan a mano donde hagan falta.
  const lugares: Partial<Record<TipoZona, [number, number, number, number]>> = {
    Recepcion: [7.8, 18.6, 1.6, 2.6], // el saliente de abajo a la derecha, junto al portón
    Embalaje: [1.5, 18.75, 2.6, 2.3],
    Cuarentena: [4.5, 18.75, 2.2, 2.3],
    Salon: [2.8, 2.45, 3, 1.4],
  }
  const zonas = (Object.keys(lugares) as TipoZona[]).map((tipo) => {
    const [x, y, ancho, largo] = lugares[tipo]!
    return { id: nuevoId(), tipo, nombre: ZONAS[tipo].nombre, codigo: ZONAS[tipo].codigo, x, y, ancho, largo, rotacion: 0 }
  })
  return {
    plano: { nombre: 'Depósito de ejemplo', ancho: 8.7, largo: 20.1, alto: 4, croquisEscala: 0.02, croquisX: 0, croquisY: 0, croquisOpacidad: 0.5, contorno: contornoEmpire() },
    sectores, estanterias, zonas,
  }
}
