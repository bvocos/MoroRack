import { expect, type Page } from '@playwright/test'

/**
 * Una versión nueva publicada con la web abierta: el archivo de la pantalla de Tienda Nube ya no existe (404). Con Vite
 * de desarrollo, el archivo es el módulo de la vista; en producción sería /assets/TiendaNubeView-<código>.js.
 */
export const VISTA_TN = '/src/views/TiendaNubeView.vue'

/** Hace dar 404 al archivo de la pantalla las `veces` indicadas (Infinity: siempre). Devuelve cuántas veces se pidió. */
export async function sinArchivoDeTiendaNube(page: Page, veces = Infinity) {
  const pedidos = { total: 0 }
  // Sólo el módulo de la vista: Vite de desarrollo pide su estilo en la misma ruta con «?vue&type=style».
  await page.route(u => u.pathname === VISTA_TN && u.search === '', async ruta => {
    if (++pedidos.total <= veces) return ruta.fulfill({ status: 404, contentType: 'text/plain', body: 'Not Found' })
    return ruta.fallback()
  })
  return pedidos
}

/** Cuántas veces el navegador cargó la página entera en `ruta` (recargas). */
export function contarCargas(page: Page, ruta: string) {
  const cargas = { total: 0 }
  page.on('request', r => {
    if (r.isNavigationRequest() && r.frame() === page.mainFrame() && new URL(r.url()).pathname === ruta) cargas.total++
  })
  return cargas
}

/** Por el menú, como la persona: en el celular primero se abre. */
export async function irPorMenu(page: Page, texto: string) {
  const abrir = page.getByRole('button', { name: 'Menú principal' })
  if (await abrir.isVisible()) await abrir.click()
  await page.getByRole('navigation', { name: 'Principal' }).getByRole('link', { name: texto, exact: true }).click()
}

export const avisoVersion = (page: Page) => page.locator('[data-prueba="version-nueva"]')

export async function enTiendaNube(page: Page) {
  await expect(page).toHaveURL(/\/tienda-nube$/)
  await expect(page).toHaveTitle('Conexión con Tienda Nube · MoroRack')
  await expect(page.getByRole('heading', { level: 1, name: 'Conexión con Tienda Nube' })).toBeVisible()
}
