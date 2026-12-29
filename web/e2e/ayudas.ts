import { expect, request, type APIRequestContext, type Page, type Response, type Route } from '@playwright/test'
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

/** El documento del plano: GET o PUT a /api/deposito, con o sin ?plantaId=…. Compara la ruta exacta,
 *  así no coincide con /api/deposito/plantas, /croquis ni /ubicaciones. */
export const esPlano = (url: string | URL) => new URL(url).pathname === '/api/deposito'

/** La respuesta al guardado del plano (PUT /api/deposito?plantaId=…). */
export const esGuardadoPlano = (r: Response) => r.request().method() === 'PUT' && esPlano(r.url())

/** El POST de movimientos (sin el GET de «lo último», que va a la misma ruta con parámetros). */
export const esPostMovimientos = (u: URL) => u.pathname.endsWith('/api/stock/movimientos') && u.search === ''

// ——— El selector de ubicación (Stock) ———

export const selector = (page: Page) => page.locator('[data-prueba="selector"]')

/** Abre el plano del selector si está cerrado (en el celular arranca cerrado). */
export async function abrirPlano(page: Page) {
  const boton = selector(page).locator('[data-prueba="abrir-plano"]')
  if ((await boton.getAttribute('aria-expanded')) !== 'true') await boton.click()
  await expect(boton).toHaveAttribute('aria-expanded', 'true')
}

/** Elige ver el plano en 3D o como lista (queda guardado en el navegador). */
export async function vistaDelPlano(page: Page, vista: '3D' | 'Lista') {
  await abrirPlano(page)
  await selector(page).getByRole('button', { name: vista, exact: true }).click()
  if (vista === '3D') await expect(selector(page).locator('canvas')).toBeVisible()
  else await expect(selector(page).locator('[data-prueba="lista-lugares"]')).toBeVisible()
}

/**
 * Toca un punto del plano (metros; z, la altura) en el 3D chico del selector, como con el dedo o el mouse. La cámara puede
 * estar todavía acomodándose: se repite hasta que pase `luego`, que verifica lo que se tenía que abrir o elegir.
 */
export async function tocarEn3D(page: Page, punto: { x: number; y: number }, z: number, luego: () => Promise<void>) {
  const lienzo = selector(page).locator('canvas')
  await expect(lienzo).toBeVisible()
  await lienzo.scrollIntoViewIfNeeded()
  await expect.poll(() => page.evaluate(() => (window as unknown as { __vista3d?: { dibujos: number } }).__vista3d?.dibujos ?? 0)).toBeGreaterThan(0)
  await expect(async () => {
    const p = await page.evaluate(([x, y, alto]) =>
      (window as unknown as { __vista3d: { pantalla: (x: number, y: number, z: number) => { x: number; y: number } | null } }).__vista3d.pantalla(x, y, alto),
    [punto.x, punto.y, z] as const)
    expect(p).not.toBeNull()
    await page.mouse.click(p!.x, p!.y)
    await luego()
  }).toPass({ timeout: 20_000 })
}

/** El frente abierto en el selector y uno de sus lugares. */
export const frente = (page: Page) => selector(page).locator('[data-prueba="frente"]')
export const lugarDelFrente = (page: Page, codigo: string) => frente(page).locator(`[data-prueba="lugar"][data-codigo="${codigo}"]`)

/** «Guardás en …», «Sale de …»: lo elegido como ubicación del paso. */
export const destino = (page: Page) => page.locator('.lector .lugares .lugar').last().locator('b')

// ——— La carga inicial ———

export const carga = (page: Page) => page.locator('[data-prueba="carga"]')
export const filaDe = (page: Page, sku: string) => carga(page).locator(`[data-prueba="fila"][data-codigo="${sku}"]`)
