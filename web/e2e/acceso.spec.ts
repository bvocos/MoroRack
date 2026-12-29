import { expect } from '@playwright/test'
import { test } from './planoAislado'
import { sesionDe } from './entorno'
import { IDS } from './plano'
import { esGuardadoPlano } from './ayudas'

test.use({ storageState: sesionDe('encargado') })

test('doble acceso comparte por defecto y separa sólo el espacio indicado', async ({ page }) => {
  const api = page.request
  const ubicaciones = async () => (await (await api.get('/api/deposito/ubicaciones')).json()) as { id: string; codigo: string }[]
  const antes = await ubicaciones()
  const abrir = async () => {
    await page.goto('/deposito')
    await page.locator(`[data-id="${IDS.rack}"]`).click()
  }
  async function guardar() {
    const respuesta = page.waitForResponse(esGuardadoPlano)
    await page.getByRole('button', { name: 'Guardar', exact: true }).click()
    expect((await respuesta).status()).toBe(200)
  }
  await abrir()
  await page.getByRole('button', { name: 'Doble acceso' }).click()
  await page.locator('#pasillo-b').selectOption('4')
  await guardar()
  expect(await ubicaciones()).toEqual(antes)
  await page.locator('#acceso-espacio').selectOption('2')
  await page.locator('#fondo-a').fill('35')
  await page.locator('#fondo-b').fill('26')
  const aplicar = page.getByRole('button', { name: /Aplicar asignación/ })
  await expect(aplicar).toBeDisabled()
  await page.locator('#fondo-b').fill('20')
  await aplicar.click()
  await expect(page.locator('.codigos')).toContainText('P01-E01-B01-C02')
  await page.getByRole('button', { name: 'Deshacer', exact: true }).click()
  await expect(page.locator('.codigos')).toContainText('Compartida')
  await page.getByRole('button', { name: 'Rehacer', exact: true }).click()
  await guardar()
  const despues = await ubicaciones()
  expect(despues).toHaveLength(antes.length + 1)
  expect(despues.filter(u => u.codigo !== 'P01-E01-B01-C02')).toEqual(antes)
  await abrir()
  await expect(page.locator('#pasillo-b')).toHaveValue('4')
  await expect(page.locator('.codigos')).toContainText('Libre · 5 cm')
  await page.getByRole('button', { name: '3D', exact: true }).click()
  await page.locator('#b3d-codigo').fill('P01-E01-B01-C02')
  await page.locator('#b3d-codigo').press('Enter')
  await expect(page.locator('.vista3d .ficha')).toContainText('Cara B · pasillo 4')
  await page.locator('#b3d-codigo').fill('P01-E01-N01-C01')
  await page.locator('#b3d-codigo').press('Enter')
  await page.getByRole('button', { name: 'Ver desde B' }).click()
  await page.getByRole('button', { name: 'Ver desde A' }).click()
  await expect(page.locator('.vista3d .ficha')).toContainText('Compartida')
  expect(await ubicaciones()).toEqual(despues)
})
