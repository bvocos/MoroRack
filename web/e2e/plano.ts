/**
 * El plano de las pruebas. Cada prueba usa sus propias ubicaciones, así no dependen del orden:
 * - P01-E01 rack 3 × 2, P01-E02 modular 3 × 3, P01-E03 cajones 3 × 2, P01-E04 mesa: guardar, mover, retirar, elegir.
 * - P01-E05 rack de 4 niveles: uno por tamaño de pantalla (computadora, tablet, celular).
 * - P01-E06 rack 3 × 3: los pedidos de Tienda Nube (armar, devolver, salió sin registrar; N03, uno por pantalla).
 * - P02-E01 rack de 3 niveles: los cambios de plano con stock (quitar un nivel, renumerar el pasillo).
 * - Zonas CUARENTENA y RECEPCION.
 */
export const SECTOR = '00000000-0000-0000-0000-0000000e2e01'
export const IDS = {
  rack: '00000000-0000-0000-0000-0000000e2e11',
  modular: '00000000-0000-0000-0000-0000000e2e12',
  cajones: '00000000-0000-0000-0000-0000000e2e13',
  mesa: '00000000-0000-0000-0000-0000000e2e14',
  pantallas: '00000000-0000-0000-0000-0000000e2e15',
  pedidos: '00000000-0000-0000-0000-0000000e2e16',
  plano: '00000000-0000-0000-0000-0000000e2e21',
  cuarentena: '00000000-0000-0000-0000-0000000e2e31',
  recepcion: '00000000-0000-0000-0000-0000000e2e32',
}

const pieza = (id: string, pasillo: number, numero: number, x: number, y: number, niveles: number, posicionesPorNivel: number, mueble: object | null) =>
  ({ id, pasillo, numero, x, y, rotacion: 0, ancho: 1.7, alto: 1.8, profundidad: 0.6, niveles, posicionesPorNivel, sectorId: SECTOR, mueble })

export const estanteriaPlano = (pasillo: number, niveles: number) => pieza(IDS.plano, pasillo, 1, 2, 6.5, niveles, 1, null)

/** El documento completo; las pruebas de plano cambian sólo P02-E01. */
export function documento(pasilloPlano = 2, nivelesPlano = 3) {
  return {
    plano: { nombre: 'Depósito de prueba', ancho: 20, largo: 12, alto: 4, croquisEscala: 0.02, croquisX: 0, croquisY: 0, croquisOpacidad: 0.5 },
    sectores: [{ id: SECTOR, nombre: 'Calzado', color: '#2e7d32', x: 7.5, y: 2, ancho: 14, largo: 2.4, rotacion: 0 }],
    estanterias: [
      pieza(IDS.rack, 1, 1, 1.5, 2, 3, 2, null),
      pieza(IDS.modular, 1, 2, 4, 2, 3, 3, { tipo: 'Modular' }),
      pieza(IDS.cajones, 1, 3, 6.5, 2, 3, 2, { tipo: 'Cajones', mostrarCajones: true }),
      { ...pieza(IDS.mesa, 1, 4, 9, 2, 0, 0, { tipo: 'Mesa', colorSuperficie: '#1745ac', estanteInferior: false }), alto: 0.9 },
      pieza(IDS.pantallas, 1, 5, 11.5, 2, 4, 1, null),
      pieza(IDS.pedidos, 1, 6, 14, 6.5, 3, 3, null),
      estanteriaPlano(pasilloPlano, nivelesPlano),
    ],
    zonas: [
      { id: IDS.cuarentena, tipo: 'Cuarentena', nombre: 'Cuarentena', codigo: 'CUARENTENA', x: 16, y: 9.5, ancho: 3, largo: 2.5, rotacion: 0 },
      { id: IDS.recepcion, tipo: 'Recepcion', nombre: 'Recepción', codigo: 'RECEPCION', x: 11, y: 9.5, ancho: 3, largo: 2, rotacion: 0 },
    ],
  }
}

export const PLANO = documento()
