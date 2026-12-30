import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { IDS } from './plano'

test.use({ storageState: sesionDe('encargado') })

test('sólo se atenúa el rack interpuesto y se puede elegir la ubicación detrás', async ({ page }) => {
  const boton = (name: string) => page.getByRole('button', { name, exact: true })
  const cantidades = () => page.evaluate(() =>
    (window as unknown as { __vista3d: { instanciasTransparentes(): number[] } }).__vista3d.instanciasTransparentes())
  await page.goto('/deposito')
  // Interponer el rack de tres ubicaciones en el borrador, sin guardar.
  await page.locator('[data-id="' + IDS.plano + '"]').click()
  for (const [campo, valor] of [['#e-x', '1,5'], ['#e-y', '3,4']] as const) {
    await page.locator(campo).fill(valor)
    await page.locator(campo).blur()
  }
  await boton('3D').click()
  const buscar = page.locator('#b3d-codigo')
  await buscar.fill('P01-E01')
  await buscar.press('Enter')
  const ficha = page.locator('.vista3d .ficha')
  await expect(ficha).toContainText('P01-E01')
  const auto = boton('Transparencia automática')
  await expect.poll(async () => (await cantidades())[1]).toBe(3)
  await auto.click()
  await expect.poll(cantidades).toEqual([0, 0])
  await expect(ficha).toContainText('P01-E01')
  await auto.click()
  await expect.poll(async () => (await cantidades())[1]).toBe(3)
  const canvas = page.locator('.vista3d canvas').first()
  await expect(async () => {
    await canvas.click({ position: await canvas.evaluate(el => ({ x: el.clientWidth / 2 - 30, y: el.clientHeight / 2 })) })
    await expect(ficha).toContainText('P01-E01-N', { timeout: 500 })
  }).toPass({ timeout: 5000 })
})
