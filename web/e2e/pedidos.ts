import { expect, type APIRequestContext, type Page } from '@playwright/test'
import { apiDe, idUbicacion } from './ayudas'
import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import { DIR_ESTADO, type Perfil } from './entorno'
import { enLaTienda, type PedidoTn } from './tiendaNubeFalsa'

/** Códigos de barras del Dux falso. */
export const BARRAS = {
  joma415: '7790000004150',
  joma42: '7790000004200',
  vainilla: '7790000010202',
  bp1028: '7790000102800',
  pelotas: '7790000000003',
}

/** «Revisar ahora», como el administrador: lee de la tienda falsa lo modificado. */
export async function revisar() {
  const api = await apiDe('admin')
  const r = await api.post('/api/tiendanube/revisar')
  expect(r.ok(), await r.text()).toBe(true)
}

/** El pedido se carga (o cambia) en la tienda falsa y MoroRack lo lee. Devuelve su Id en MoroRack. */
export async function llega(p: PedidoTn): Promise<string> {
  await enLaTienda(p)
  await revisar()
  const api = await apiDe('admin')
  const { pedidos } = await (await api.get('/api/pedidos')).json() as { pedidos: { id: string; numero: number }[] }
  const fila = pedidos.find(x => x.numero === p.numero)
  expect(fila, `El pedido #${p.numero} no llegó a MoroRack.`).toBeTruthy()
  return fila!.id
}

export async function detalle(api: APIRequestContext, id: string) {
  const r = await api.get(`/api/pedidos/${id}`)
  expect(r.ok()).toBe(true)
  return r.json()
}

/** Lo toma y saca lo indicado por la API, como si se hubiera escaneado. */
export async function armarPorApi(perfil: Perfil, id: string, retiros: [ubicacion: string, barras: string, cantidad: number][]) {
  const api = await apiDe(perfil)
  expect((await api.post(`/api/pedidos/${id}/tomar`)).ok()).toBe(true)
  for (const [ubicacion, codigo, cantidad] of retiros) {
    const r = await api.post(`/api/pedidos/${id}/retiros`, { data: { ubicacionId: await idUbicacion(api, ubicacion), codigo, cantidad, idLectura: crypto.randomUUID() } })
    expect(r.ok(), await r.text()).toBe(true)
  }
}

export const campo = (page: Page) => page.locator('#p-lectura')
export const avisoPedido = (page: Page) => page.locator('[data-prueba="aviso"]')

/** Como la pistola, en la pantalla del pedido. */
export async function leerEnPedido(page: Page, codigo: string) {
  await campo(page).pressSequentially(codigo)
  await campo(page).press('Enter')
}

/**
 * Una consulta en la base de esta corrida (en postgres-pruebas), para dejar datos como los dejaba una versión anterior. La
 * conexión sale de TEST_SQL_CONNECTION, como en preparar.ts.
 */
export async function enLaBase(consulta: string, valores: unknown[] = []) {
  const { default: pg } = await import('pg')
  const partes = Object.fromEntries(process.env.TEST_SQL_CONNECTION!.split(';').filter(Boolean).map(p => { const [k, ...v] = p.split('='); return [k!.trim().toLowerCase(), v.join('=')] }))
  const c = new pg.Client({ host: partes.host, port: Number(partes.port ?? 5432), user: partes.username, password: partes.password,
    database: readFileSync(join(DIR_ESTADO, 'base.txt'), 'utf8').trim() })
  await c.connect()
  try { return (await c.query(consulta, valores)).rows } finally { await c.end() }
}

export async function abrirPedido(page: Page, id: string) {
  await page.goto(`/pedidos/${id}`)
  await expect(page.locator('h1')).toContainText('Pedido #')
}
