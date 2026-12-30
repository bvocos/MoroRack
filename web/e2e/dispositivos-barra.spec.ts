import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { IDS } from './plano'

test.use({ storageState: sesionDe('encargado') })

test('la barra reserva una fila en escritorio y hasta dos en tablet sin perder la selección', async ({ page }, info) => {
  await page.goto('/deposito')
  await page.locator('svg.plano [data-id="' + IDS.rack + '"]').click()
  const barra = page.getByRole('toolbar', { name: 'Herramientas del plano' })
  if (info.project.name === 'celular') {
    await expect(barra).toBeHidden()
    await expect(page.locator('.barra-movil')).toBeVisible()
    return
  }
  await expect(page.locator('.seleccion').first()).toBeVisible()
  const alto = await page.locator('.barra-vista, [role="toolbar"][aria-label="Herramientas del plano"]').evaluateAll(els => {
    const cajas = els.map(el => el.getBoundingClientRect())
    return Math.max(...cajas.map(c => c.bottom)) - Math.min(...cajas.map(c => c.top))
  })
  expect(await barra.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
  expect(alto).toBeLessThanOrEqual(info.project.name === 'tablet' ? 104 : 56)
  const mas = barra.getByRole('button', { name: 'Más herramientas del plano' })
  const fila = page.getByRole('button', { name: 'Fila', exact: true })
  await expect(fila).toBeHidden()
  await mas.click()
  await expect(fila).toBeVisible()
  await expect(mas).toHaveAttribute('aria-expanded', 'true')
  await fila.press('Escape')
  await expect(fila).toBeHidden()
  await expect(mas).toBeFocused()
  await expect(barra.getByRole('button', { name: 'Girar a la derecha' })).toBeEnabled()
})
