import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import { fileURLToPath } from 'node:url'

/** Puertos propios de las pruebas: no chocan con la API (5314) ni la web (5174) de todos los días. */
export const PUERTO_WEB = 5190
export const PUERTO_API = 5390
export const PUERTO_DUX = 5391
export const PUERTO_TN = 5392
export const BASE = `http://localhost:${PUERTO_WEB}`

/** Lo temporal de una corrida: sesiones, contraseñas y registros. No se sube nunca (está en .gitignore). */
export const DIR_ESTADO = join(fileURLToPath(new URL('.', import.meta.url)), '.estado')
export const PERFILES = ['admin', 'encargado', 'recepcion', 'armador', 'armador2', 'embalador', 'consulta'] as const
export type Perfil = (typeof PERFILES)[number]

/** La sesión ya abierta de cada perfil (cookie), para no entrar por pantalla en cada prueba. */
export const sesionDe = (perfil: Perfil) => join(DIR_ESTADO, `sesion-${perfil}.json`)

/** Contraseñas generadas para esta corrida. Sólo las usa la prueba de entrar por pantalla. */
export function passwordDe(perfil: Perfil): string {
  return (JSON.parse(readFileSync(join(DIR_ESTADO, 'secretos.json'), 'utf8')) as Record<string, string>)[perfil]!
}
