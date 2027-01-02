import { expect, test, type Locator } from '@playwright/test'
import { sesionDe } from './entorno'
import { IDS } from './plano'

test.use({ storageState: sesionDe('encargado') })

async function sinObstruccion(lienzo: Locator, ficha: Locator) {
  await expect(ficha).toBeVisible()
  await expect.poll(async () => {
    const dibujo = await lienzo.boundingBox()
    const panel = await ficha.boundingBox()
    return !!dibujo && !!panel && dibujo.height > 0 && dibujo.y + dibujo.height <= panel.y
  }).toBe(true)
}

test('encuadre móvil en horizontal y vertical con ficha plegable en 2D y 3D', async ({ page }, info) => {
  const boton = (name: string) => page.getByRole('button', { name, exact: true })
  const svg = page.locator('svg.plano')
  const rack = svg.locator('[data-id="' + IDS.tramos + '"]')
  const panel = page.getByLabel('Datos de lo elegido', { exact: true })
  let verificarAlVolver: (() => Promise<void>) | undefined
  const movil = info.project.name === 'celular'
  const tablet = info.project.name === 'tablet'
  async function comprobarTablet(lienzo: Locator) {
    for (const [width, height] of [[820, 1180], [1180, 820]]) {
      await page.setViewportSize({ width, height })
      await expect(boton('Administrar plantas')).toBeInViewport({ ratio: 1 })
      await expect(page.locator('.acciones-encabezado')).toBeInViewport({ ratio: 1 })
      await expect.poll(async () => {
        const caja = (await lienzo.boundingBox())!
        return caja.y < 320 && caja.height > height * 0.6 && caja.y + caja.height <= height
      }).toBe(true)
      expect(await page.evaluate(() => document.body.scrollWidth)).toBeLessThanOrEqual(width)
    }
  }
  await page.goto('/deposito')
  if (movil) {
    await rack.tap()
    await boton('Pantalla completa').tap()
    await page.setViewportSize({ width: 844, height: 390 })
    await expect(page.locator('.deposito.movil.completa')).toBeVisible()
    const cdp = await page.context().newCDPSession(page)
    await cdp.send('Emulation.setSafeAreaInsetsOverride', { insets: { left: 44, right: 44, bottom: 21 } })
    await expect.poll(async () => (await svg.boundingBox())!.x).toBeGreaterThanOrEqual(44)
    const margen = (await panel.boundingBox())!
    expect(margen.x + margen.width).toBeLessThanOrEqual(844 - 44)
    expect(margen.y + margen.height).toBeLessThanOrEqual(390 - 21)
    const piso = svg.locator(':scope > path[fill-rule="evenodd"]').first()
    const tirador = panel.locator('.tirador')
    await sinObstruccion(piso, panel)
    for (const abierto of [true, false]) {
      await tirador.tap()
      await expect(tirador).toHaveAttribute('aria-expanded', String(abierto))
      await sinObstruccion(svg, panel)
      await sinObstruccion(piso, panel)
    }
    // Un pellizco desplazado cambia tanto la escala como el centro.
    const caja = (await svg.boundingBox())!
    const x = caja.x + caja.width / 2, y = caja.y + caja.height / 2
    const camara = () => svg.evaluate(el => {
      const plano = el as SVGSVGElement
      const v = plano.viewBox.baseVal
      return { x: v.x + v.width / 2, y: v.y + v.height / 2, escala: plano.getScreenCTM()!.a }
    })
    const inicial = await camara()
    await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x: x - 40, y }, { x: x + 40, y }] })
    await cdp.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [{ x: x - 50, y }, { x: x + 90, y }] })
    await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] })
    await cdp.send('Emulation.setSafeAreaInsetsOverride', { insets: {} })
    await cdp.detach()
    await expect.poll(async () => (await camara()).escala).toBeGreaterThan(inicial.escala)
    const manual = await camara()
    expect(manual.x).not.toBeCloseTo(inicial.x)
    const comprobarCamara = async () => {
      const actual = await camara()
      expect(actual.x).toBeCloseTo(manual.x)
      expect(actual.y).toBeCloseTo(manual.y)
      expect(actual.escala).toBeCloseTo(manual.escala)
    }
    await tirador.tap()
    await expect(tirador).toHaveAttribute('aria-expanded', 'true')
    await sinObstruccion(svg, panel)
    await comprobarCamara()
    await page.setViewportSize({ width: 390, height: 844 })
    await expect.poll(async () => (await svg.boundingBox())!.width).toBeLessThan(390)
    await comprobarCamara()
    await page.setViewportSize({ width: 844, height: 390 })
    await expect.poll(async () => (await svg.boundingBox())!.width).toBeGreaterThan(390)
    await comprobarCamara()
    await tirador.tap()
    verificarAlVolver = comprobarCamara
  } else {
    await rack.click()
    await expect(panel.locator('.tirador')).toHaveCount(0)
    await expect(page.locator('#e-ancho')).toBeVisible()
    if (tablet) await comprobarTablet(svg)
  }
  await expect(rack).toHaveClass(/elegida/)
  await boton('3D').click()
  const ficha = page.locator('.vista3d .ficha')
  await expect(ficha).toContainText('P07-E01')
  if (tablet) {
    await comprobarTablet(page.locator('.vista3d canvas').first())
    await expect(ficha).toContainText('P07-E01')
  }
  if (movil) {
    const canvas = page.locator('.vista3d canvas').first()
    await sinObstruccion(canvas, ficha)
    const area = (await canvas.boundingBox())!
    const cdp = await page.context().newCDPSession(page)
    const y = area.y + area.height / 2
    await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x: 230, y }] })
    await cdp.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [{ x: 310, y }] })
    await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] })
    await expect(ficha).toContainText('P07-E01')
    await cdp.detach()
    await ficha.locator('.plegar').tap()
    await expect(ficha.locator('.plegar')).toHaveAttribute('aria-expanded', 'true')
    await sinObstruccion(canvas, ficha)
    await page.setViewportSize({ width: 390, height: 844 })
    await sinObstruccion(canvas, ficha)
    await boton('Opciones del plano').tap()
    await page.getByLabel('Ver un pasillo').selectOption('7')
    await page.touchscreen.tap(8, 100)
    await expect(page.getByLabel('Ver un pasillo')).toBeHidden()
  }
  await boton('2D').click()
  await expect(rack).toHaveClass(/elegida/)
  await expect(panel).toContainText('P07-E01')
  if (movil) {
    await sinObstruccion(svg, panel)
    await verificarAlVolver!()
    await expect(panel.locator('.tirador')).toHaveAttribute('aria-expanded', 'true')
    await boton('3D').tap()
    await expect(ficha).toContainText('P07-E01')
    await boton('Opciones del plano').tap()
    await expect(page.getByLabel('Ver un pasillo')).toHaveValue('7')
  }
})
