import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'

test.use({ storageState: sesionDe('encargado') })

test('3D se carga al pedirlo y conserva el primer cuadro hasta un cambio real de tamaño', async ({ page }) => {
  await page.addInitScript(() => {
    const proto = HTMLCanvasElement.prototype
    const ancho = Object.getOwnPropertyDescriptor(proto, 'width')!
    Object.defineProperty(proto, 'width', {
      ...ancho,
      set(this: HTMLCanvasElement, valor: number) {
        const padre = this.closest<HTMLElement>('.lienzo3d')
        if (padre && this.width === valor &&
            this.height === Math.floor(padre.clientHeight * Math.min(devicePixelRatio, 2))) {
          this.dataset.reinicio = 'sí'
        }
        ancho.set!.call(this, valor)
      },
    })
  })
  const modulo = /\/Vista3D\.vue(?:\?|$)/
  const cargas: string[] = []
  page.on('request', r => { if (modulo.test(r.url())) cargas.push(r.url()) })
  await page.goto('/deposito')
  const boton = (name: string) => page.getByRole('button', { name, exact: true })
  await expect(page.locator('svg.plano')).toBeVisible()
  expect(cargas).toHaveLength(0)
  const canvas = page.locator('.vista3d canvas').first()
  for (let i = 0; i < 2; i++) {
    await boton('3D').click()
    await expect(canvas).toBeVisible()
    await canvas.evaluate(() => new Promise<void>(resolve =>
      requestAnimationFrame(() => requestAnimationFrame(() => resolve()))))
    expect(cargas.length).toBeGreaterThan(0)
    await expect(canvas).not.toHaveAttribute('data-reinicio', 'sí')
    const ancho = await canvas.getAttribute('width')
    const size = page.viewportSize()!
    await page.setViewportSize({ ...size, width: size.width + 32 })
    await expect(canvas).not.toHaveAttribute('width', ancho!)
    await boton('2D').click()
    await expect(canvas).toHaveCount(0)
  }
})
