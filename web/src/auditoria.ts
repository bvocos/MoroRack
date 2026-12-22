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
  DebeCambiarPassword: 'Debe elegir contraseña',
  TokenUltimos4: 'Token, termina en', Deposito: 'Depósito', Activa: 'Actualiza solo', FrecuenciaMinutos: 'Minutos entre lecturas',
}

// Contadores internos del ingreso: no son un cambio que haya hecho alguien.
const OCULTOS = ['IntentosFallidos', 'BloqueadoHasta', 'IdDeposito']
const ENTIDADES: Record<string, string> = { ConexionDux: 'conexión' }

export const nombreEntidad = (entidad: string) => ENTIDADES[entidad] ?? entidad.toLowerCase()

function texto(valor: unknown, campo: string): string {
  if (valor === null || valor === undefined || valor === '' || valor === '{}') return ''
  if (campo === 'AjustesJson')
    return Object.entries(JSON.parse(String(valor)) as Record<string, boolean>).map(([p, si]) => `${si ? 'con' : 'sin'} ${p}`).join(', ')
  if (typeof valor === 'boolean') return valor ? 'sí' : 'no'
  return String(valor)
}

/** Cada cambio en una línea: «Perfil: armador → recepcion». En un alta sólo el valor nuevo. */
export function lineas(registro: Registro): string[] {
  const detalle = JSON.parse(registro.detalleJson) as Record<string, { antes: unknown; ahora: unknown }>
  return Object.entries(detalle).flatMap(([campo, { antes, ahora }]) => {
    const [a, b] = [texto(antes, campo), texto(ahora, campo)]
    if (OCULTOS.includes(campo) || (!a && !b)) return []
    const nombre = CAMPOS[campo] ?? campo
    return [registro.accion === 'Cambio' && campo !== 'Contraseña' ? `${nombre}: ${a || 'ninguno'} → ${b || 'ninguno'}` : `${nombre}: ${b || a}`]
  })
}
