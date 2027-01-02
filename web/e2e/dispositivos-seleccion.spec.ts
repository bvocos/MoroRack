import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { IDS } from './plano'

test.use({ storageState: sesionDe('encargado') })

test('conserva el mueble y su ficha entre vistas hasta deseleccionar', async ({ page }) => {
  const boton = (name: string) => page.getByRole('button', { name, exact: true })
  const ficha = page.locator('.vista3d .ficha')
  const panel = page.getByLabel('Datos de lo elegido', { exact: true })
  await page.goto('/deposito')
  await page.locator('[data-id="' + IDS.rack + '"]').click()
  await expect(panel).toContainText('P01-E01')
  await boton('3D').click()
  await expect(ficha).toContainText('P01-E01')
  await boton('2D').click()
  await expect(panel).toContainText('P01-E01')
  await boton('3D').click()
  await expect(ficha).toContainText('P01-E01')
  await page.locator('.vista3d canvas').first().click({ position: { x: 10, y: 100 } })
  await expect(ficha).toBeHidden()
  await boton('2D').click()
  await expect(panel.filter({ hasText: 'P01-E01' })).toHaveCount(0)
  await boton('3D').click()
  await expect(ficha).toBeHidden()

  const buscar = page.locator('#b3d-codigo')
  await buscar.fill('P01-E02')
  await buscar.press('Enter')
  await expect(ficha).toContainText('P01-E02')
  await boton('2D').click()
  await expect(panel).toContainText('P01-E02')
})

test('al cambiar de planta no reaparece la selección anterior', async ({ page }, info) => {
  const ruta = '/api/deposito/plantas'
  const alta = await page.request.post(ruta, { data: {
    nombre: 'Selección ' + info.project.name, establecimiento: 'Principal', orden: 2, elevacion: 5,
  } })
  expect(alta.ok()).toBeTruthy()
  const { id } = await alta.json()
  try {
    await page.goto('/deposito')
    const planta = page.getByLabel('Planta del plano')
    const cambiar = async (valor: string) => {
      if (!await planta.isVisible()) await page.getByRole('button', { name: 'Opciones del plano' }).click()
      await planta.selectOption(valor)
      await expect(planta).toHaveValue(valor)
      await expect(planta.or(page.getByRole('button', { name: 'Opciones del plano' })).and(page.locator(':focus'))).toHaveCount(1)
    }
    await page.locator('[data-id="' + IDS.rack + '"]').click()
    const baja = await planta.inputValue()
    await page.getByRole('button', { name: '3D', exact: true }).click()
    await expect(page.locator('.vista3d .ficha')).toContainText('P01-E01')
    await cambiar(id)
    await expect(page.getByText('Todavía no se dibujó el plano.')).toBeVisible()
    await cambiar(baja)
    await expect(page.locator('svg.plano, .vista3d canvas').first()).toBeVisible()
    await expect(page.locator('.vista3d .ficha')).toBeHidden()
    await expect(page.getByLabel('Datos de lo elegido', { exact: true }).filter({ hasText: 'P01-E01' })).toHaveCount(0)
  } finally {
    expect((await page.request.delete(ruta + '/' + id)).ok()).toBeTruthy()
  }
})
