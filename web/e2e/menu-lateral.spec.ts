import { expect, test, type Page } from '@playwright/test'
import { sesionDe } from './entorno'

/** El menú al costado de la computadora en pantallas bajas, y el plano, donde el menú no ocupa lugar. */
test.use({ storageState: sesionDe('admin') })

const principal = (page: Page) => page.getByRole('navigation', { name: 'Principal' })
const plegar = (page: Page) => page.locator('[data-prueba="plegar-menu"]')
const abrirMenu = (page: Page) => page.getByRole('button', { name: 'Menú principal', exact: true })

async function elegir(page: Page, plegado: boolean) {
  await page.evaluate((p) => localStorage.setItem('mororack.menu.plegado', p ? 'si' : 'no'), plegado)
  await page.reload()
  await expect(plegar(page)).toHaveAttribute('aria-expanded', plegado ? 'false' : 'true')
}

/** Dentro de la pantalla sin desplazar nada, y lo de arriba en su centro es él mismo (no lo tapa otra cosa). */
async function aLaVista(page: Page, nombre: string, el: ReturnType<Page['locator']>) {
  const caja = await el.boundingBox()
  const { width, height } = page.viewportSize()!
  expect(caja, nombre).not.toBeNull()
  expect(caja!.y, nombre).toBeGreaterThanOrEqual(0)
  expect(caja!.y + caja!.height, nombre).toBeLessThanOrEqual(height)
  expect(caja!.x + caja!.width, nombre).toBeLessThanOrEqual(width)
  expect(caja!.height, nombre).toBeGreaterThanOrEqual(44)
  expect(await el.evaluate((e) => { const r = e.getBoundingClientRect(); const arriba = document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2); return !!arriba && e.contains(arriba) }), nombre).toBe(true)
}

for (const tamano of [{ width: 1366, height: 650 }, { width: 1280, height: 600 }]) {
  for (const plegado of [true, false]) {
    test(`en ${tamano.width}x${tamano.height} ${plegado ? 'plegado' : 'abierto'}, el pie se ve siempre y la lista se alcanza`, async ({ page }) => {
      await page.setViewportSize(tamano)
      await page.goto('/pedidos')
      await elegir(page, plegado)
      const pie = page.locator('.lateral-pie')
      await aLaVista(page, 'usuario', pie.getByRole('link', { name: 'Administrador' }))
      await aLaVista(page, 'Salir', pie.getByRole('button', { name: 'Salir' }))
      await aLaVista(page, 'plegar', plegar(page))
      await plegar(page).click({ trial: true })
      await pie.getByRole('button', { name: 'Salir' }).click({ trial: true })

      // La sección activa queda a la vista.
      await aLaVista(page, 'activa', principal(page).locator('[aria-current="page"]'))

      // El último ítem se alcanza desplazando sólo la lista; el pie no se mueve.
      const ultimo = principal(page).getByRole('link', { name: 'Auditoría', exact: true })
      const antes = await pie.boundingBox()
      await ultimo.scrollIntoViewIfNeeded()
      await aLaVista(page, 'Auditoría', ultimo)
      expect(await pie.boundingBox()).toEqual(antes)
      expect(await page.evaluate(() => window.scrollY)).toBe(0)
      await ultimo.click()
      await expect(page).toHaveURL(/\/auditoria$/)
      await aLaVista(page, 'Auditoría activa', principal(page).locator('[aria-current="page"]'))
      await aLaVista(page, 'Salir', pie.getByRole('button', { name: 'Salir' }))
    })
  }
}

test('plegado en pantalla baja: el nombre al pasar o enfocar no lo corta el desplazamiento de la lista', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 600 })
  await page.goto('/pedidos')
  await elegir(page, true)
  const nombre = page.locator('[data-prueba="nombre-menu"]')
  for (const texto of ['Auditoría', 'Inicio']) {
    const item = principal(page).getByRole('link', { name: texto, exact: true })
    await item.scrollIntoViewIfNeeded()
    await item.hover()
    await expect(nombre).toHaveText(texto)
    await aLaVistaEntero(page, nombre)
  }
  await page.mouse.move(900, 300)
  await expect(nombre).toBeHidden()
  // Con el teclado.
  await plegar(page).focus()
  await page.keyboard.press('Shift+Tab')
  await page.keyboard.press('Shift+Tab')
  await expect(page.locator(':focus')).toHaveAccessibleName('Administrador')
  await expect(nombre).toHaveText('Administrador')
  await aLaVistaEntero(page, nombre)
})

async function aLaVistaEntero(page: Page, el: ReturnType<Page['locator']>) {
  const caja = (await el.boundingBox())!
  const { width, height } = page.viewportSize()!
  expect(caja.y).toBeGreaterThanOrEqual(0)
  expect(caja.y + caja.height).toBeLessThanOrEqual(height)
  expect(caja.x + caja.width).toBeLessThanOrEqual(width)
  // Nada lo recorta: se ve entero por encima de la lista.
  expect(await el.evaluate((e) => {
    // No recibe clics a propósito: se le habilitan un momento para preguntar qué hay arriba en sus esquinas.
    const el = e as HTMLElement
    el.style.pointerEvents = 'auto'
    const r = el.getBoundingClientRect()
    const entero = [[r.left + 2, r.top + 2], [r.right - 2, r.bottom - 2]].every(([x, y]) => el.contains(document.elementFromPoint(x!, y!)))
    el.style.pointerEvents = ''
    return entero
  })).toBe(true)
}

test('en el plano el menú no ocupa lugar: la barra de arriba con «Menú principal» lo abre por encima', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto('/stock')
  await elegir(page, false)
  await principal(page).getByRole('link', { name: 'Plano', exact: true }).click()
  await expect(page).toHaveURL(/\/deposito$/)
  await expect(page.locator('.lienzo')).toBeVisible()

  await expect(page.locator('header.barra')).toHaveCSS('height', '52px')
  await expect(page.locator('.lateral')).toBeHidden()
  expect(await page.locator('main').evaluate((m) => m.getBoundingClientRect().left)).toBe(0)

  // Se abre por encima y se cierra con Escape, al tocar afuera y al elegir; el foco vuelve al botón.
  const ancho = await page.locator('main').evaluate((m) => m.getBoundingClientRect().width)
  for (const cerrar of ['Escape', 'afuera'] as const) {
    await abrirMenu(page).click()
    await expect(principal(page)).toBeVisible()
    expect(await page.locator('main').evaluate((m) => m.getBoundingClientRect().width)).toBe(ancho)
    await principal(page).getByRole('link', { name: 'Inicio', exact: true }).focus()
    if (cerrar === 'Escape') await page.keyboard.press('Escape')
    else await page.mouse.click(1300, 700)
    await expect(principal(page)).toBeHidden()
    await expect(abrirMenu(page)).toBeFocused()
    await expect(page).toHaveURL(/\/deposito$/)
  }

  // Con un campo en uso, cerrar no le saca el foco.
  await abrirMenu(page).click()
  const buscar = page.getByPlaceholder('Mueble o ubicación')
  await buscar.focus()
  await page.keyboard.press('Escape')
  await expect(principal(page)).toBeHidden()
  await expect(buscar).toBeFocused()

  // Al salir del plano vuelve el menú al costado, como lo dejó la persona.
  await abrirMenu(page).click()
  await principal(page).getByRole('link', { name: 'Pedidos', exact: true }).click()
  await expect(page).toHaveURL(/\/pedidos$/)
  await expect(page.locator('header.barra')).toHaveCount(0)
  await expect(plegar(page)).toHaveAttribute('aria-expanded', 'true')
  await plegar(page).click()
  await principal(page).getByRole('link', { name: 'Plano', exact: true }).click()
  await expect(page.locator('.lateral')).toBeHidden()
  await abrirMenu(page).click()
  await principal(page).getByRole('link', { name: 'Stock', exact: true }).click()
  await expect(page.locator('#s-lectura')).toBeFocused()
  await expect(plegar(page)).toHaveAttribute('aria-expanded', 'false')
  expect(await page.evaluate(() => localStorage.getItem('mororack.menu.plegado'))).toBe('si')
})

test('plano en pantalla completa: tapa la barra y el menú', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto('/deposito')
  await expect(page.locator('.lienzo')).toBeVisible()
  await page.getByRole('button', { name: 'Pantalla completa', exact: true }).click()
  const completa = page.locator('.deposito.completa')
  await expect(completa).toBeVisible()
  expect(await completa.evaluate((e) => { const r = e.getBoundingClientRect(); return [r.top, r.left, r.width, r.height] })).toEqual([0, 0, 1440, 900])
  expect(await page.evaluate(() => document.querySelector('.deposito.completa')!.contains(document.elementFromPoint(20, 20)))).toBe(true)
  await page.getByRole('button', { name: 'Salir de pantalla completa', exact: true }).click()
  await expect(completa).toHaveCount(0)
  await expect(abrirMenu(page)).toBeVisible()
})
