import type { Persona } from './sesion'

export interface Requisito {
  publica?: boolean
  soloAdministrador?: boolean
  permiso?: string
}

/** Adónde mandar a alguien que quiere entrar a una pantalla; null = puede pasar. */
export function desvio(ruta: string, requisito: Requisito, persona: Persona | null): string | null {
  if (!persona) return requisito.publica ? null : '/ingresar'
  if (persona.debeCambiarPassword) return ruta === '/mi-password' ? null : '/mi-password'
  if (requisito.publica) return '/'
  if (requisito.soloAdministrador && persona.perfil !== 'administrador') return '/'
  if (requisito.permiso && !persona.permisos.includes(requisito.permiso)) return '/'
  return null
}
