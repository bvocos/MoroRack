import { SECTORES_SUGERIDOS, ZONAS, type Documento, type Estanteria, type TipoZona } from './modelo'

/**
 * Un depósito inventado para probar el editor y la vista 3D. Sólo existe en desarrollo y sólo se carga si alguien lo
 * pide con el botón; no se guarda solo.
 */
export function planoEjemplo(nuevoId: () => string): Documento {
  const sectores = SECTORES_SUGERIDOS.map((s, i) => ({
    id: nuevoId(), ...s,
    x: 4.5 + (i % 3) * 7, y: 3.5 + Math.floor(i / 3) * 6.5, ancho: 6.6, largo: 6, rotacion: 0,
  }))
  const estanterias: Estanteria[] = []
  // Tres pasillos dobles: una fila mira al norte y la otra al sur, lomo con lomo.
  for (let pasillo = 1; pasillo <= 3; pasillo++)
    for (let i = 0; i < 6; i++)
      for (const lado of [0, 1]) {
        const sector = sectores[(pasillo - 1) + (i >= 3 ? 3 : 0)]!
        estanterias.push({
          id: nuevoId(), pasillo, numero: i * 2 + lado + 1,
          x: 2.25 + (pasillo - 1) * 7 + (i % 3) * 1.5, y: 2.75 + (i >= 3 ? 6.5 : 0) + lado * 0.5,
          rotacion: lado ? 0 : 180, ancho: 1.5, profundidad: 0.5, alto: 2.2,
          niveles: pasillo === 3 && i >= 3 ? 3 : 5, posicionesPorNivel: pasillo === 2 ? 2 : 1, sectorId: sector.id,
        })
      }
  const zonas = (Object.keys(ZONAS) as TipoZona[]).map((tipo, i) => ({
    id: nuevoId(), tipo, nombre: ZONAS[tipo].nombre, codigo: ZONAS[tipo].codigo,
    x: 23.2, y: 1.8 + i * 3.1, ancho: 2.4, largo: 2.6, rotacion: 0,
  }))
  return {
    plano: { nombre: 'Depósito de ejemplo', ancho: 25, largo: 14, alto: 4, croquisEscala: 0.02, croquisX: 0, croquisY: 0, croquisOpacidad: 0.5 },
    sectores, estanterias, zonas,
  }
}
