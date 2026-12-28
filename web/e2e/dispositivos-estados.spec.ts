import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { apiDe, guardarPorApi } from './ayudas'
import { enLaTienda, type PedidoTn } from './tiendaNubeFalsa'
import { abrirPedido, avisoPedido, campo, llega, revisar } from './pedidos'

test.use({ storageState: sesionDe('encargado') })

/** Un pedido y una ubicación de P01-E06-N02 por tamaño de pantalla, con EST-LISTA: las tres corridas no se pisan. */
const PANTALLA: Record<string, number> = { computadora: 1, tablet: 2, celular: 3 }

const sinDesborde = async (page: import('@playwright/test').Page) =>
  expect(await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)).toBeLessThanOrEqual(0)

test('los dos estados, el filtro «falta registrar» y cerrar sin descontar entran en la pantalla', async ({ page }, info) => {
  const n = PANTALLA[info.project.name] ?? 1
  await guardarPorApi(await apiDe('encargado'), `P01-E06-N02-C0${n}`, '7790000130006', 1)
  const pedido: PedidoTn = { id: 920720 + n, numero: 720 + n, productos: [{ sku: 'EST-LISTA', nombre: 'Estado Lista Sola', cantidad: 1 }] }
  const id = await llega(pedido)
  await enLaTienda({ ...pedido, envio: 'shipped' })
  await revisar()

  await page.goto('/pedidos')
  await expect(page.locator('[data-prueba="ultima-revision"]')).toBeVisible()
  await expect(page.locator('[data-prueba="actualizar"]')).toBeVisible()
  await page.locator('[data-prueba="filtro-registrar"]').click()
  const fila = page.locator(`[data-numero="${720 + n}"]`)
  await expect(fila).toContainText('Falta registrar de dónde salió')
  await expect(fila).toContainText('Despachado')
  await sinDesborde(page)
  await info.attach('lista', { body: await page.screenshot({ fullPage: true }), contentType: 'image/png' })

  await abrirPedido(page, id)
  await expect(page.locator('[data-prueba="estado-mororack"]')).toContainText('Despachado')
  await expect(page.locator('[data-prueba="estado-tienda"]')).toContainText('Despachado')
  // El campo de lectura sigue a mano para registrar de dónde salió.
  await expect(campo(page)).toBeVisible()
  await expect(campo(page)).toBeInViewport()
  await sinDesborde(page)
  await info.attach('pedido', { body: await page.screenshot({ fullPage: true }), contentType: 'image/png' })
  await page.locator('[data-prueba="cerrar-sin-descontar"]').click()
  await page.locator('#motivo-sin-descontar').fill('Salió del local')
  await page.locator('[data-prueba="confirmar-sin-descontar"]').click()
  await expect(avisoPedido(page)).toContainText('quedó cerrado sin descontar')
  await expect(page.locator('[data-prueba="sin-registrar"]')).toHaveCount(0)
  await sinDesborde(page)
})
