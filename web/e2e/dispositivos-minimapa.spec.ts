import { expect, test, type Page } from '@playwright/test'
import { sesionDe } from './entorno'
import { apiDe, guardarPorApi, idArticulo } from './ayudas'
import { abrirPedido, campo, llega } from './pedidos'

test.use({ storageState: sesionDe('armador') })

/**
 * El minimapa al preparar un pedido, en las tres pantallas. Cada pantalla tiene su pedido (731 a 733); los productos
 * MAPA-* del Dux falso no los usa ninguna otra prueba. MAPA-1 en un rack de P01-E01 y MAPA-2 en la cajonera P01-E03: el
 * orden sugerido va primero al más cercano a la entrada.
 */
const PANTALLA: Record<string, number> = { computadora: 1, tablet: 2, celular: 3 }
const BARRAS = { uno: '7790000140001', dos: '7790000140002', local: '7790000140003' }

const sinDesborde = async (page: Page) =>
  expect(await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)).toBeLessThanOrEqual(0)

test('el minimapa muestra dónde está cada producto, antes y después de tomar el pedido, sin sacarle el foco a la pistola', async ({ page }, info) => {
  const n = PANTALLA[info.project.name] ?? 1
  const api = await apiDe('encargado')
  await guardarPorApi(api, 'P01-E01-N03-C02', BARRAS.uno, 5)
  await guardarPorApi(api, 'P01-E03-N02-C01', BARRAS.dos, 5)
  expect((await api.put('/api/stock/articulos/local', { data: { ids: [await idArticulo(api, BARRAS.local)], enLocal: true } })).ok()).toBe(true)
  const id = await llega({ id: 910730 + n, numero: 730 + n, productos: [
    { sku: 'MAPA-1', nombre: 'Minimapa Uno', cantidad: 2 },
    { sku: 'MAPA-2', nombre: 'Minimapa Dos', cantidad: 1 },
    { sku: 'MAPA-LOC', nombre: 'Minimapa del Local', cantidad: 1 },
    { sku: 'MAPA-SIN', nombre: 'Minimapa Sin Ubicar', cantidad: 1 },
  ] })

  // Antes de tomarlo: el mapa, los puntos numerados en orden y el primero en grande.
  await abrirPedido(page, id)
  const mapa = page.locator('[data-prueba="minimapa"]')
  await expect(mapa.locator('[data-prueba="mapa"]')).toBeVisible()
  await expect(mapa.locator('[data-prueba="punto"]')).toHaveCount(2)
  const paradas = mapa.locator('[data-prueba="parada"]')
  await expect(paradas).toHaveText([/^1\s*Minimapa Uno.*P01-E01-N03-C02 · sacá 2/, /^2\s*Minimapa Dos.*P01-E03-N02-C01 · sacá 1/, /^L\s*Minimapa del Local.*En el local/, /^\?\s*Minimapa Sin Ubicar.*Sin ubicar/])
  await expect(mapa.locator('[data-prueba="donde-codigo"]')).toHaveText('P01-E01-N03-C02')
  await expect(mapa.locator('[data-prueba="donde-palabras"]')).toContainText('Pasillo 1')
  await expect(mapa.locator('[data-prueba="donde-palabras"]')).toContainText('Nivel 3')
  await expect(mapa.locator('[data-prueba="donde-sacar"]')).toContainText('Sacá 2')
  await expect(mapa.locator('[data-prueba="lugar-marcado"]')).toHaveAttribute('data-codigo', 'P01-E01-N03-C02')
  await expect(page.getByRole('button', { name: 'Ver en 3D' })).toBeVisible()
  await sinDesborde(page)
  await info.attach('antes-de-tomar', { body: await page.screenshot({ fullPage: true }), contentType: 'image/png' })

  // Lo toma: el campo de lectura queda a la vista y con el foco; tocar un producto del mapa no se lo saca.
  await page.getByRole('button', { name: 'Armar este pedido' }).click()
  await expect(campo(page)).toBeFocused()
  await paradas.nth(1).click()
  await expect(mapa.locator('[data-prueba="donde-codigo"]')).toHaveText('P01-E03-N02-C01')
  await expect(mapa.locator('[data-prueba="lugar-marcado"]')).toHaveAttribute('data-codigo', 'P01-E03-N02-C01')
  await expect(mapa.locator('[data-prueba="punto"].actual')).toHaveAttribute('data-numero', '2')
  await expect(campo(page)).toBeFocused()
  // El mapa va debajo del campo: no lo tapa.
  const caja = (await campo(page).boundingBox())!
  const tapado = await page.evaluate(({ x, y }) => !document.elementFromPoint(x, y)?.closest('#p-lectura'), { x: caja.x + caja.width / 2, y: caja.y + caja.height / 2 })
  expect(tapado).toBe(false)

  // Lo del local y lo sin ubicar, sin mapa y en palabras.
  await paradas.nth(2).click()
  await expect(mapa.locator('[data-prueba="donde-local"]')).toContainText('Está en el LOCAL')
  await paradas.nth(3).click()
  await expect(mapa.locator('[data-prueba="donde-sin-ubicar"]')).toContainText('Sin ubicar')
  await expect(campo(page)).toBeFocused()
  await sinDesborde(page)
  await info.attach('armando', { body: await page.screenshot({ fullPage: true }), contentType: 'image/png' })
})
