export type EstadoModulo = 'Disponible' | 'Planificado'

export interface Modulo {
  clave: string
  nombre: string
  descripcion: string
  fase: number
  estado: EstadoModulo
}

/** El módulo que toca construir: el planificado de menor fase. */
export function proximoModulo(modulos: Modulo[]): Modulo | undefined {
  return modulos.filter((m) => m.estado === 'Planificado').sort((a, b) => a.fase - b.fase)[0]
}
