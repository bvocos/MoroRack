import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'

test.use({ storageState: sesionDe('encargado') })

test('previsualiza y aplica el DXF sin perder muebles', async ({ page }) => {
  await page.goto('/deposito')
  const entrada = page.locator('input[accept*=".dxf"]')
  await expect(entrada).toBeAttached()
  const ids = () => page.locator('[data-id]').evaluateAll(items => items.map(i => i.getAttribute('data-id')).sort())
  const antes = await ids()
  expect(antes.length).toBeGreaterThan(0)
  const archivo = '0 SECTION 2 ENTITIES 0 LWPOLYLINE 8 Muros 70 1 10 0 20 0 10 220 20 0 10 220 20 140 10 0 20 140 0 ARC 8 Curvas 0 ENDSEC 0 EOF'
  await entrada.setInputFiles({ name:'plano.dxf', mimeType:'application/dxf', buffer:Buffer.from(archivo.split(' ').join('\n')) })
  const aplicar = page.getByRole('button',{name:'Aplicar DXF'})
  await expect(aplicar).toBeDisabled()
  await expect(page.getByText(/Geometrías incompatibles/)).toBeVisible()
  await page.getByLabel('Curvas').uncheck()
  await expect(page.getByText(/Geometrías incompatibles/)).toHaveCount(0)
  await page.getByLabel('Metros por unidad').fill('0,1')
  await expect(page.getByText(/22 × 14 m/)).toBeVisible()
  await aplicar.click()
  await expect(aplicar).toHaveCount(0)
  expect(await ids()).toEqual(antes)
})
