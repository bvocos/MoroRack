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

/** Solo la base descartable creada por preparar.ts para esta tanda. */
export async function baseDePantallas() {
  const { default: pg } = await import('pg')
  const database = readFileSync(join(DIR_ESTADO, 'base.txt'), 'utf8').trim()
  if (!/^mororack_e2e_[a-f0-9]{12}$/.test(database)) throw new Error('Se requiere la base temporal de Playwright.')
  const partes = Object.fromEntries(process.env.TEST_SQL_CONNECTION!.split(';').filter(Boolean).map(p => { const [k, ...v] = p.split('='); return [k!.trim().toLowerCase(), v.join('=')] }))
  const c = new pg.Client({ host: partes.host, port: Number(partes.port ?? 5432), user: partes.username, password: partes.password,
    database })
  await c.connect()
  try {
    await verificarTanda(c)
    return c
  } catch (error) {
    await c.end()
    throw error
  }
}

export async function verificarTanda(c: import('pg').Client) {
  const marca = process.env.MORORACK_TANDA
  const { rows } = await c.query(`SELECT datname, shobj_description(oid, 'pg_database') AS marca
    FROM pg_database WHERE datname = current_database()`)
  if (!marca || !/^mororack_e2e_[a-f0-9]{12}$/.test(rows[0]?.datname) || rows[0].marca !== 'e2e:' + marca)
    throw new Error('Se requiere la base de esta tanda de Playwright.')
}
