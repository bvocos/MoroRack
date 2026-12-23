import { expect, request, type APIRequestContext, type Page, type Route } from '@playwright/test'
import { BASE, sesionDe, type Perfil } from './entorno'

/** La API con la sesión de un perfil: para preparar datos y verificar saldos sin pasar por la pantalla. */
export const apiDe = (perfil: Perfil): Promise<APIRequestContext> => request.newContext({ baseURL: BASE, storageState: sesionDe(perfil) })

export async function lectura(api: APIRequestContext, codigo: string) {
  const r = await api.get(`/api/stock/lectura?codigo=${encodeURIComponent(codigo)}`)
  expect(r.ok()).toBe(true)
  return r.json()
}
export const idUbicacion = async (api: APIRequestContext, codigo: string): Promise<string> => (await lectura(api, codigo)).ubicacion.id
export const idArticulo = async (api: APIRequestContext, barras: string): Promise<string> => (await lectura(api, barras)).articulos[0].id

/** Lo que hay de un artículo (por su código de barras) en una ubicación. */
export async function saldo(api: APIRequestContext, codigo: string, barras: string): Promise<number> {
  const [ubicacion, articulo] = [await idUbicacion(api, codigo), await idArticulo(api, barras)]
  const r = await (await api.get(`/api/stock/ubicaciones/${ubicacion}`)).json()
  return r.contenido.find((c: { articulo: { id: string } }) => c.articulo.id === articulo)?.cantidad ?? 0
}

export async function guardarPorApi(api: APIRequestContext, codigo: string, barras: string, cantidad: number) {
  const r = await api.post('/api/stock/movimientos', { data: { articuloId: await idArticulo(api, barras), cantidad, haciaId: await idUbicacion(api, codigo) } })
  expect(r.ok(), await r.text()).toBe(true)
}

export async function irAStock(page: Page, modo: 'guardar' | 'mover' | 'retirar' | 'consultar') {
  await page.goto(`/stock?modo=${modo}`)
  await expect(page.locator('#s-lectura')).toBeFocused()
}

/** Como la pistola: el código de corrido y Enter. No espera el resultado, así se pueden encadenar lecturas muy seguidas. */
export async function escanear(page: Page, codigo: string) {
  const campo = page.locator('#s-lectura')
  await campo.pressSequentially(codigo)
  await campo.press('Enter')
}

export const aviso = (page: Page) => page.locator('.lector .aviso').first()
export const avisoCola = (page: Page) => page.locator('.lector').getByRole('alert')

/** Escanea una ubicación y espera a que quede tomada. */
export async function enUbicacion(page: Page, codigo: string) {
  await escanear(page, codigo)
  await expect(aviso(page)).toContainText(`${codigo}:`)
}

export async function cambiarModo(page: Page, modo: 'Guardar' | 'Mover' | 'Retirar' | 'Consultar') {
  await page.locator('.modos').getByText(modo, { exact: true }).click()
}

/** Detiene un pedido hasta que se llame a la función devuelta: para ver qué pasa mientras está en curso. */
export function retener(page: Page, patron: string | RegExp | ((url: URL) => boolean), cuantos = 1): { soltar: () => void } {
  let soltar!: () => void
  const suelto = new Promise<void>(r => { soltar = r })
  let retenidos = 0
  void page.route(patron, async (ruta: Route) => {
    if (ruta.request().method() === 'OPTIONS' || retenidos >= cuantos) return ruta.fallback()
    retenidos++
    await suelto
    await ruta.fallback()
  })
  return { soltar }
}

/** El POST de movimientos (sin el GET de «lo último», que va a la misma ruta con parámetros). */
export const esPostMovimientos = (u: URL) => u.pathname.endsWith('/api/stock/movimientos') && u.search === ''
