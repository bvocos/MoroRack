import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { apiDe, guardarPorApi } from './ayudas'
import { abrirPedido, avisoPedido, BARRAS, leerEnPedido, llega } from './pedidos'

test.use({ storageState: sesionDe('armador') })

/** Un pedido y una ubicación de P01-E06-N03 por tamaño de pantalla: las tres corridas no se pisan. */
const PANTALLA: Record<string, number> = { computadora: 1, tablet: 2, celular: 3 }

const sinDesborde = async (page: import('@playwright/test').Page) =>
  expect(await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)).toBeLessThanOrEqual(0)

test('la lista y el armado de un pedido entran en la pantalla', async ({ page }, info) => {
  const n = PANTALLA[info.project.name] ?? 1
  const ubicacion = `P01-E06-N03-C0${n}`
  await guardarPorApi(await apiDe('armador'), ubicacion, BARRAS.pelotas, 1)
  const id = await llega({ id: 920200 + n, numero: 200 + n, productos: [{ sku: 'PEL-3', nombre: 'Pelotas x3', cantidad: 1 }] })

  await page.goto('/pedidos')
  await expect(page.locator(`[data-numero="${200 + n}"]`)).toBeVisible()
  await sinDesborde(page)
  await info.attach('lista', { body: await page.screenshot({ fullPage: true }), contentType: 'image/png' })

  await abrirPedido(page, id)
  await expect(page.locator('.lineas li[data-sku="PEL-3"] .ubicacion', { hasText: ubicacion })).toBeVisible()
  await page.getByRole('button', { name: 'Armar este pedido' }).click()
  await leerEnPedido(page, ubicacion)
  await leerEnPedido(page, BARRAS.pelotas)
  await expect(avisoPedido(page)).toHaveText('Pedido armado. Listo para el control de embalaje.')
  await sinDesborde(page)
  await info.attach('pedido', { body: await page.screenshot({ fullPage: true }), contentType: 'image/png' })
})
