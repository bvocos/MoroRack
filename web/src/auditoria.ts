export interface Registro {
  id: number
  fechaHora: string
  usuario: string
  accion: string
  entidad: string
  descripcion: string
  detalleJson: string
}

const CAMPOS: Record<string, string> = {
  Nombre: 'Nombre', NombreUsuario: 'Usuario', Perfil: 'Perfil', AjustesJson: 'Permisos ajustados', Activo: 'Activo',
  DebeCambiarPassword: 'Debe elegir contraseña', IntentosFallidos: 'Intentos fallidos', BloqueadoHasta: 'Bloqueado hasta',
}

function texto(valor: unknown): string {
  if (valor === null || valor === undefined || valor === '' || valor === '{}') return ''
  if (typeof valor === 'boolean') return valor ? 'sí' : 'no'
  return String(valor)
}

/** Cada cambio en una línea: «Perfil: armador → recepcion». En un alta sólo el valor nuevo. */
export function lineas(registro: Registro): string[] {
  const detalle = JSON.parse(registro.detalleJson) as Record<string, { antes: unknown; ahora: unknown }>
  return Object.entries(detalle).flatMap(([campo, { antes, ahora }]) => {
    const [a, b] = [texto(antes), texto(ahora)]
    if (!a && !b) return []
    const nombre = CAMPOS[campo] ?? campo
    return [registro.accion === 'Cambio' && campo !== 'Contraseña' ? `${nombre}: ${a || 'vacío'} → ${b || 'vacío'}` : `${nombre}: ${b || a}`]
  })
}
