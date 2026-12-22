export interface Usuario {
  id: string
  nombre: string
  nombreUsuario: string
  perfil: string
  activo: boolean
  debeCambiarPassword: boolean
  bloqueado: boolean
  ajustes: Record<string, boolean>
}

export interface Opciones {
  perfiles: { clave: string; nombre: string; descripcion: string; permisos: string[] }[]
  modulos: { clave: string; nombre: string; acciones: { permiso: string; nombre: string }[] }[]
}

/** Lo elegido, guardado como diferencias con el perfil: true agrega, false quita. */
export function ajustesDesde(delPerfil: string[], elegidos: string[]): Record<string, boolean> {
  return Object.fromEntries([
    ...elegidos.filter((p) => !delPerfil.includes(p)).map((p) => [p, true] as const),
    ...delPerfil.filter((p) => !elegidos.includes(p)).map((p) => [p, false] as const),
  ])
}

export function permisosEfectivos(delPerfil: string[], ajustes: Record<string, boolean>): string[] {
  const agregados = Object.keys(ajustes).filter((p) => ajustes[p] && !delPerfil.includes(p))
  return [...delPerfil.filter((p) => ajustes[p] !== false), ...agregados]
}
