import { test, expect } from '@playwright/test'
import { sesionDe } from './entorno'
import { IDS } from './plano'

test.use({ storageState: sesionDe('encargado') })

test('el teclado conserva campo activo, borrador y encuadre', async ({ page }, info) => {
  const movil = info.project.name === 'celular'
  const tamanos = movil ? [[568, 320], [390, 844]] : [[1180, 820]]
  if (info.project.name === 'tablet') tamanos.push([820, 1180])
  if (info.project.name === 'computadora')
    await page.addInitScript(() => Object.defineProperty(window, 'visualViewport', { value: undefined }))
  for (const [width, height] of tamanos) {
    await page.setViewportSize({ width, height })
    await page.goto('/deposito')
    const svg = page.locator('svg.plano')
    const rack = svg.locator('[data-id="' + IDS.tramos + '"]')
    await rack.click()
    await expect(rack).toHaveClass(/elegida/)
    if (!movil) {
      const campo = page.locator('#e-pasillo')
      await campo.scrollIntoViewIfNeeded()
      const antes = await page.evaluate(() => window.scrollY)
      await campo.fill('8')
      await page.setViewportSize({ width, height: 465 })
      await expect(campo).toBeInViewport({ ratio: 1 })
      await expect(campo).toBeFocused()
      await page.setViewportSize({ width, height })
      await expect(campo).toHaveValue('8')
      await expect.poll(() => page.evaluate(() => window.scrollY)).toBe(antes)
      await campo.fill('7')
      continue
    }
    for (const vista of ['2D', '3D']) {
      await page.getByRole('button', { name: vista, exact: true }).tap()
      const plano = vista === '2D' ? svg : page.locator('canvas').first()
      const campo = page.locator('.busqueda-movil input')
      await expect(plano).toBeVisible()
      await campo.fill('P07')
      if (vista === '2D') {
        const previo = await svg.getAttribute('viewBox')
        await svg.hover()
        await page.mouse.wheel(0, -150)
        await expect.poll(() => svg.getAttribute('viewBox')).not.toBe(previo)
      }
      const zoom = vista === '2D' ? await svg.getAttribute('viewBox') : null
      const inicial = await plano.boundingBox()
      const reducido = Math.round(height * 0.57)
      await page.setViewportSize({ width, height: reducido })
      await expect.poll(async () => (await plano.boundingBox())!.height).toBeGreaterThan(reducido / 2)
      await expect(campo).toBeInViewport({ ratio: 1 })
      await page.setViewportSize({ width, height })
      await expect.poll(() => plano.boundingBox()).toEqual(inicial)
      await expect(campo).toHaveValue('P07')
      if (width === 390) {
        // Safari puede reducir sólo el área visible, sin cambiar el viewport de diseño.
        await page.evaluate(() => {
          const vv = window.visualViewport!
          Object.defineProperty(vv, 'height', { value: innerHeight / 2, configurable: true })
          vv.dispatchEvent(new Event('resize'))
        })
        await expect.poll(async () => {
          const caja = (await plano.boundingBox())!
          return caja.y + caja.height
        }).toBeLessThanOrEqual(height / 2)
        await page.evaluate(() => {
          Reflect.deleteProperty(window.visualViewport!, 'height')
          window.visualViewport!.dispatchEvent(new Event('resize'))
        })
        await expect.poll(() => plano.boundingBox()).toEqual(inicial)
      }
      if (zoom) {
        // El ajuste de escala introduce redondeos de coma flotante al invertir el cambio.
        const valores = zoom.split(' ').map(Number)
        await expect.poll(async () => (await svg.getAttribute('viewBox'))!.split(' ').map(Number))
          .toEqual(valores.map(n => expect.closeTo(n, 10)))
      }
      if (width === 390 && vista === '3D') {
        await page.setViewportSize({ width: 844, height: 390 })
        await expect(campo).toHaveValue('P07')
        await expect(campo).toBeFocused()
        await expect(campo).toBeInViewport({ ratio: 1 })
      }
      await campo.blur()
    }
    await page.getByRole('button', { name: '2D', exact: true }).tap()
    await expect(rack).toHaveClass(/elegida/)
  }
})
