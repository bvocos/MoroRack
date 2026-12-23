import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { apiDe, escanear, guardarPorApi, irAStock } from './ayudas'

test.use({ storageState: sesionDe('consulta') })

test('un producto se ve en el 3D con sus ubicaciones resaltadas', async ({ page }) => {
  const api = await apiDe('encargado')
  await guardarPorApi(api, 'P01-E03-N03-C02', '7790000010201', 3)
  await guardarPorApi(api, 'RECEPCION', '7790000010201', 1)

  await irAStock(page, 'consultar')
  await escanear(page, '7790000010201')
  await expect(page.locator('.consulta h2')).toHaveText('Grip Ultra')
  await expect(page.locator('.consulta .lista li')).toHaveCount(2)
  await page.getByRole('button', { name: 'Ver en 3D' }).click()
  const dialogo = page.getByRole('dialog', { name: /P01-E03-N03-C02/ })
  await expect(dialogo.locator('canvas')).toBeVisible()
  const resaltadas = dialogo.locator('.vista3d')
  await expect(resaltadas).toHaveAttribute('data-resaltadas', /\S/)
  expect(((await resaltadas.getAttribute('data-resaltadas')) ?? '').split(' ').sort()).toEqual(['P01-E03-N03-C02', 'RECEPCION'])
})

test('una ubicación se ve sola en el 3D', async ({ page }) => {
  await irAStock(page, 'consultar')
  await escanear(page, 'P01-E01-N01-C02')
  await expect(page.locator('.consulta h2')).toHaveText('P01-E01-N01-C02')
  await page.getByRole('button', { name: 'Ver en 3D' }).click()
  await expect(page.getByRole('dialog').locator('.vista3d')).toHaveAttribute('data-resaltadas', 'P01-E01-N01-C02')
})
