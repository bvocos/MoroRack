import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { apiDe, guardarPorApi, lectura, saldo } from './ayudas'
import { IDS } from './plano'

test.use({ storageState: sesionDe('encargado') })

test('quitar un nivel con stock no se guarda; renumerar el pasillo mantiene el stock con el código nuevo', async ({ page }) => {
  const api = await apiDe('encargado')
  await guardarPorApi(api, 'P02-E01-N03', '7790000000003', 2)
  const antes = (await lectura(api, 'P02-E01-N03')).ubicacion.id

  await page.goto('/deposito')
  await page.locator(`[data-id="${IDS.plano}"]`).click()
  await expect(page.locator('#e-pasillo')).toHaveValue('2')

  // Un gesto completo, incluso con varios eventos, ocupa una sola entrada del historial.
  await expect(page.locator('[data-tamano]')).toHaveCount(8)
  const extremo = page.locator('[data-tamano="5"]')
  const arrastrar = async () => {
    const caja = (await extremo.boundingBox())!
    const x = caja.x + caja.width / 2, y = caja.y + caja.height / 2
    await page.mouse.move(x, y)
    await page.mouse.down()
    await page.mouse.move(x + 65, y, { steps: 10 })
    await expect(page.locator('#e-ancho')).not.toHaveValue('1,7')
  }
  await arrastrar()
  await page.keyboard.press('Escape')
  await page.mouse.up()
  await expect(page.locator('#e-ancho')).toHaveValue('1,7')
  await arrastrar()
  await page.mouse.up()
  const nuevo = await page.locator('#e-ancho').inputValue()
  await page.keyboard.press('Control+z')
  await expect(page.locator('#e-ancho')).toHaveValue('1,7')
  await page.keyboard.press('Control+y')
  await expect(page.locator('#e-ancho')).toHaveValue(nuevo)
  await page.getByRole('button', { name: 'Central izquierda', exact: true }).click()
  await page.locator('#e-ancho').fill('4')
  await page.locator('#e-ancho').press('Tab')
  await expect(page.locator('#e-x')).toHaveValue('3,15')
  await page.locator('#e-ancho').fill('40')
  await page.locator('#e-ancho').press('Tab')
  await expect(page.locator('#e-ancho')).toHaveValue('4')
  await page.getByRole('button', { name: 'Guardar', exact: true }).click()
  await expect(page.getByText('Plano guardado')).toBeVisible()
  await page.reload()
  await page.locator(`[data-id="${IDS.plano}"]`).click()
  await expect(page.locator('#e-ancho')).toHaveValue('4')
  await expect(page.locator('#e-x')).toHaveValue('3,15')
  expect((await lectura(api, 'P02-E01-N03')).ubicacion.id).toBe(antes)
  expect(await saldo(api, 'P02-E01-N03', '7790000000003')).toBe(2)

  await page.locator('#e-niveles').fill('2')
  await page.locator('#e-niveles').press('Tab')
  await page.getByRole('button', { name: 'Guardar', exact: true }).click()
  const bloqueo = page.getByRole('dialog', { name: 'Hay mercadería en ubicaciones que se quitan' })
  await expect(bloqueo).toContainText('P02-E01-N03')
  await expect(bloqueo).toContainText('Pelotas x3')
  await bloqueo.getByRole('button', { name: 'Entendido' }).click()
  expect(await saldo(api, 'P02-E01-N03', '7790000000003')).toBe(2)

  await page.locator('#e-niveles').fill('3')
  await page.locator('#e-niveles').press('Tab')
  await page.locator('#e-pasillo').fill('3')
  await page.locator('#e-pasillo').press('Tab')
  await page.getByRole('button', { name: 'Guardar', exact: true }).click()
  const revisar = page.getByRole('dialog', { name: 'Revisá las ubicaciones afectadas' })
  await expect(revisar).toContainText('P02-E01-N03 → P03-E01-N03: 2 × Pelotas x3')
  await revisar.getByRole('button', { name: 'Guardar igual' }).click()
  await expect(page.getByText('Plano guardado')).toBeVisible()

  const despues = await lectura(api, 'P03-E01-N03')
  expect(despues.ubicacion.id).toBe(antes)
  expect(await saldo(api, 'P03-E01-N03', '7790000000003')).toBe(2)
  expect((await lectura(api, 'P02-E01-N03')).tipo).not.toBe('ubicacion')
})
