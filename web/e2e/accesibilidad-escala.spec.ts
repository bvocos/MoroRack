import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { IDS } from './plano'

test.use({ storageState: sesionDe('encargado') })

test('mil muebles conservan una parada de Tab y selección en los extremos', async ({ page }) => {
  await page.route(/\/api\/deposito(?:\?|$)/, async route => {
    const response = await route.fetch()
    const data = await response.json()
    const rack = data.estanterias.find((e: { id: string }) => e.id === IDS.rack)
    data.plano = { ...data.plano, ancho: 160, largo: 100, contorno: null }
    data.zonas = []
    data.sectores = []
    data.contenedores = []
    data.estanterias = Array.from({ length: 1000 }, (_, i) => ({
      ...rack, id: 'rack-' + i, sectorId: null, pasillo: 1 + Math.floor(i / 40), numero: 1 + i % 40,
      x: 2 + 4 * (i % 40), y: 2 + 4 * Math.floor(i / 40),
    }))
    await route.fulfill({ response, json: data })
  })
  await page.goto('/deposito')
  const plano = page.locator('svg.plano')
  const parada = plano.locator('[tabindex="0"]')
  await expect(plano.locator('.estanteria[role="button"]')).toHaveCount(1000)
  await expect(parada).toHaveCount(1)
  await parada.focus()
  await page.keyboard.press('End')
  await expect(parada).toHaveAccessibleName(/P25-E40/)
  await expect(parada).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(parada).toHaveAttribute('aria-pressed', 'true')
  await page.keyboard.press('Home')
  await expect(parada).toHaveAccessibleName(/P01-E01/)
  await expect(parada).toBeFocused()
})
