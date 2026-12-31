import { expect, test, type Browser, type Page } from '@playwright/test'
import { sesionDe, type Perfil } from './entorno'
import { apiDe } from './ayudas'
import { abrirPedido, llega } from './pedidos'

/**
 * El menú principal: al costado en la computadora (plegable), desplegable en tablet y celular, y en el celular una barra abajo
 * con Inicio, Pedidos, Stock y Más. Corre en computadora, tablet y celular.
 */

test.use({ storageState: sesionDe('admin') })

const principal = (page: Page) => page.getByRole('navigation', { name: 'Principal' })
const accesos = (page: Page) => page.getByRole('navigation', { name: 'Accesos rápidos' })
const plegar = (page: Page) => page.locator('[data-prueba="plegar-menu"]')
const abrirMenu = (page: Page) => page.getByRole('button', { name: 'Menú principal', exact: true })

/** En tablet y celular el menú se abre con el botón de arriba; en la computadora está siempre. */
async function verMenu(page: Page) {
  if (await abrirMenu(page).isVisible()) await abrirMenu(page).click()
  await expect(principal(page)).toBeVisible()
}

async function sinDesborde(page: Page) {
  await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)).toBeLessThanOrEqual(0)
}

async function como(browser: Browser, perfil: Perfil, viewport: { width: number; height: number } | null, movil: boolean) {
  const contexto = await browser.newContext({ storageState: sesionDe(perfil), ...(viewport ? { viewport } : {}), isMobile: movil, hasTouch: movil })
  return { contexto, page: await contexto.newPage() }
}

test('cada perfil ve sólo sus secciones, en tres grupos, y un grupo vacío no aparece', async ({ browser }, info) => {
  const movil = info.project.name !== 'computadora'
  const viewport = info.project.use.viewport ?? null
  const diario = ['Inicio', 'Pedidos', 'Stock', 'Local', 'Productos']
  const esperado: [Perfil, string[], string[]][] = [
    ['admin', ['Trabajo diario', 'Depósito', 'Administración'], [...diario, 'Plano', 'Etiquetas', 'Dux', 'Tienda Nube', 'Usuarios', 'Auditoría']],
    ['recepcion', ['Trabajo diario', 'Depósito'], [...diario, 'Plano', 'Etiquetas']],
    ['armador', ['Trabajo diario', 'Depósito'], [...diario, 'Plano']],
    ['consulta', ['Trabajo diario', 'Depósito'], [...diario, 'Plano']],
  ]
  for (const [perfil, grupos, secciones] of esperado) {
    const { contexto, page } = await como(browser, perfil, viewport, movil)
    await page.goto('/')
    await verMenu(page)
    await expect(principal(page).locator('.grupo'), perfil).toHaveText(grupos)
    await expect(principal(page).getByRole('link'), perfil).toHaveText(secciones)
    // Lo que no ve en el menú tampoco lo abre por la dirección ni por la API.
    if (perfil !== 'admin') {
      await page.goto('/usuarios')
      await expect(page).toHaveURL(/\/$/)
      expect((await page.request.get('/api/usuarios')).status()).toBe(403)
    }
    await contexto.close()
  }
})

test('marca la sección activa también en un pedido abierto y en las etiquetas', async ({ page }, info) => {
  const n = { computadora: 1, tablet: 2, celular: 3 }[info.project.name] ?? 1
  const id = await llega({ id: 920900 + n, numero: 900 + n, productos: [{ sku: 'PEL-3', nombre: 'Pelotas x3', cantidad: 1 }] })
  await page.goto('/pedidos/' + id)
  await verMenu(page)
  const activa = principal(page).locator('[aria-current="page"]')
  await expect(activa).toHaveCount(1)
  await expect(activa).toHaveText('Pedidos')
  await page.goto('/deposito/etiquetas')
  await verMenu(page)
  await expect(activa).toHaveText('Etiquetas')
  await page.goto('/local/nunca-exhibidos')
  await verMenu(page)
  await expect(activa).toHaveText('Local')
})

test('computadora: se pliega a íconos, muestra el nombre al pasar o enfocar y recuerda la elección', async ({ page }, info) => {
  test.skip(info.project.name !== 'computadora', 'El menú al costado es de la computadora.')
  await page.goto('/pedidos')
  await page.evaluate(() => localStorage.removeItem('mororack.menu.plegado'))
  await page.reload()
  const lateral = page.locator('.lateral')
  const ancho = () => lateral.evaluate((e) => e.getBoundingClientRect().width)
  const pedidos = principal(page).getByRole('link', { name: 'Pedidos', exact: true })
  await expect(pedidos.locator('.texto')).toBeVisible()
  const desplegado = await ancho()

  await plegar(page).click()
  await expect(plegar(page)).toHaveAttribute('aria-expanded', 'false')
  await expect.poll(ancho).toBeLessThan(desplegado / 2)
  // El nombre sigue siendo el del enlace (lectores de pantalla) y se ve al pasar el mouse o con el teclado.
  await expect(pedidos).toHaveAccessibleName('Pedidos')
  await page.mouse.move(1000, 600)
  await expect(pedidos.locator('.texto')).toHaveCSS('opacity', '0')
  await pedidos.hover()
  await expect(pedidos.locator('.texto')).toHaveCSS('opacity', '1')
  await page.mouse.move(1000, 600)
  await pedidos.focus()
  await page.keyboard.press('Shift+Tab')
  await page.keyboard.press('Tab')
  await expect(pedidos).toBeFocused()
  await expect(pedidos.locator('.texto')).toHaveCSS('opacity', '1')

  await page.reload()
  await expect(plegar(page)).toHaveAttribute('aria-expanded', 'false')
  await plegar(page).click()
  await page.reload()
  await expect(plegar(page)).toHaveAttribute('aria-expanded', 'true')
  await expect(page.locator('.barra-inferior')).toHaveCount(0)
})

test('computadora: en el plano arranca plegado sin cambiar la elección', async ({ page }, info) => {
  test.skip(info.project.name !== 'computadora', 'El menú al costado es de la computadora.')
  await page.goto('/')
  await page.evaluate(() => localStorage.setItem('mororack.menu.plegado', 'no'))
  await page.reload()
  await expect(plegar(page)).toHaveAttribute('aria-expanded', 'true')
  await principal(page).getByRole('link', { name: 'Plano', exact: true }).click()
  await expect(page).toHaveURL(/\/deposito$/)
  await expect(plegar(page)).toHaveAttribute('aria-expanded', 'false')
  // Desplegarlo en el plano vale para el plano: lo elegido sigue igual.
  await plegar(page).click()
  await expect(plegar(page)).toHaveAttribute('aria-expanded', 'true')
  await principal(page).getByRole('link', { name: 'Stock', exact: true }).click()
  await expect(page).toHaveURL(/\/stock$/)
  await expect(plegar(page)).toHaveAttribute('aria-expanded', 'true')
  expect(await page.evaluate(() => localStorage.getItem('mororack.menu.plegado'))).toBe('no')
  await principal(page).getByRole('link', { name: 'Plano', exact: true }).click()
  await expect(page).toHaveURL(/\/deposito$/)
  await expect(plegar(page)).toHaveAttribute('aria-expanded', 'false')
})

test('el menú no le saca el foco al campo de la pistola', async ({ page }, info) => {
  await page.goto('/stock')
  const pistola = page.locator('#s-lectura')
  await expect(pistola).toBeFocused()
  if (info.project.name === 'computadora') {
    await plegar(page).click()
    await expect(pistola).toBeFocused()
    await plegar(page).click()
    await expect(pistola).toBeFocused()
    await principal(page).getByRole('link', { name: 'Pedidos', exact: true }).hover()
    await expect(pistola).toBeFocused()
  }
  // Entrar a Stock por el menú deja el foco en la pistola, no en el menú.
  await page.goto('/')
  await verMenu(page)
  await principal(page).getByRole('link', { name: 'Stock', exact: true }).click()
  await expect(pistola).toBeFocused()
})

test('tablet y celular: conservan la barra de 52 px y el botón «Menú principal»', async ({ page }, info) => {
  test.skip(info.project.name === 'computadora', 'Es de tablet y celular.')
  await page.goto('/stock')
  await expect(page.locator('header.barra')).toHaveCSS('height', '52px')
  await expect(principal(page)).toBeHidden()
  await abrirMenu(page).click()
  await expect(abrirMenu(page)).toHaveAttribute('aria-expanded', 'true')
  await expect(principal(page)).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(principal(page)).toBeHidden()
  await expect(abrirMenu(page)).toHaveAttribute('aria-expanded', 'false')
  await abrirMenu(page).click()
  await principal(page).getByRole('link', { name: 'Pedidos', exact: true }).click()
  await expect(page).toHaveURL(/\/pedidos$/)
  await expect(principal(page)).toBeHidden()
  if (info.project.name === 'tablet') await expect(accesos(page)).toHaveCount(0)
  await sinDesborde(page)
})

test('celular: la barra de abajo lleva a Inicio, Pedidos y Stock, y «Más» abre el menú completo', async ({ page }, info) => {
  test.skip(info.project.name !== 'celular', 'La barra de abajo es del celular.')
  await page.goto('/')
  await expect(accesos(page).getByRole('link')).toHaveText(['Inicio', 'Pedidos', 'Stock'])
  await expect(accesos(page).getByRole('link', { name: 'Inicio' })).toHaveAttribute('aria-current', 'page')
  await accesos(page).getByRole('link', { name: 'Stock' }).click()
  await expect(page).toHaveURL(/\/stock$/)
  await expect(accesos(page).getByRole('link', { name: 'Stock' })).toHaveAttribute('aria-current', 'page')
  const mas = accesos(page).getByRole('button', { name: 'Más' })
  await mas.click()
  await expect(mas).toHaveAttribute('aria-expanded', 'true')
  await expect(principal(page).getByRole('link', { name: 'Auditoría', exact: true })).toBeVisible()
  await principal(page).getByRole('link', { name: 'Local', exact: true }).click()
  await expect(page).toHaveURL(/\/local$/)
  await expect(principal(page)).toBeHidden()
  // Una sección que no está en la barra marca «Más».
  await expect(mas).toHaveClass(/activa/)
  for (const t of await accesos(page).locator('.item').all()) expect((await t.boundingBox())!.height).toBeGreaterThanOrEqual(44)
})

test('celular: la barra de abajo nunca tapa botones ni avisos', async ({ page }, info) => {
  test.skip(info.project.name !== 'celular', 'La barra de abajo es del celular.')
  // El celular más angosto que se usa: sin desplazamiento de costado desde 360 px.
  await page.setViewportSize({ width: 360, height: 740 })
  for (const ruta of ['/', '/pedidos', '/stock', '/local', '/productos', '/auditoria']) {
    await page.goto(ruta)
    await expect(accesos(page)).toBeVisible()
    // Al fondo de la página (que puede crecer mientras carga), nada queda debajo de la barra.
    await expect.poll(() => page.evaluate(() => {
      window.scrollTo(0, document.documentElement.scrollHeight)
      const barra = document.querySelector('.barra-inferior')!.getBoundingClientRect().top
      const main = document.querySelector('main')!
      return [...main.querySelectorAll('button, a, input, [role="alert"], [role="status"], .p-message')]
        .filter((e) => { const r = e.getBoundingClientRect(); return r.height > 0 && r.bottom > barra && r.top < innerHeight })
        .map((e) => e.outerHTML.slice(0, 160))
    }), { message: ruta }).toEqual([])
    await sinDesborde(page)
  }
  // Los avisos flotantes suben por encima de la barra.
  await page.goto('/stock')
  const barra = await accesos(page).boundingBox()
  expect(await page.evaluate(() => getComputedStyle(document.body).getPropertyValue('--alto-barra-inferior').trim())).toBe('60px')
  const abajo = await page.evaluate(() => {
    const t = document.createElement('div')
    t.className = 'p-toast p-toast-bottom-center'
    t.style.position = 'fixed'
    document.body.append(t)
    const b = parseFloat(getComputedStyle(t).bottom)
    t.remove()
    return b
  })
  expect(abajo).toBeGreaterThanOrEqual(barra!.height)
})

test('celular: sin barra de abajo en el plano, con el teclado abierto ni mientras se arma un pedido', async ({ browser }, info) => {
  test.skip(info.project.name !== 'celular', 'La barra de abajo es del celular.')
  const { contexto, page } = await como(browser, 'armador', { width: 390, height: 844 }, true)
  await page.goto('/deposito')
  await expect(page.locator('.lienzo')).toBeVisible()
  await expect(accesos(page)).toHaveCount(0)

  // El teclado achica el alto visible con un campo de texto enfocado; sin achicarse (la pistola sola) la barra sigue.
  await page.goto('/stock')
  await expect(page.locator('#s-lectura')).toBeFocused()
  await expect(accesos(page)).toBeVisible()
  await page.setViewportSize({ width: 390, height: 500 })
  await expect(accesos(page)).toHaveCount(0)
  await page.setViewportSize({ width: 390, height: 844 })
  await expect(accesos(page)).toBeVisible()

  const id = await llega({ id: 920910, numero: 910, productos: [{ sku: 'PEL-3', nombre: 'Pelotas x3', cantidad: 1 }] })
  await abrirPedido(page, id)
  await expect(accesos(page)).toBeVisible()
  const api = await apiDe('armador')
  try {
    await page.getByRole('button', { name: 'Armar este pedido' }).click()
    await expect(page.locator('#p-lectura')).toBeVisible()
    await expect(accesos(page)).toHaveCount(0)
  } finally {
    // Queda como estaba: nadie lo está armando.
    await api.post(`/api/pedidos/${id}/soltar`)
  }
  await contexto.close()
})
