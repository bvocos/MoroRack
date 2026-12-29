import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { IDS } from './plano'

test.use({ storageState: sesionDe('encargado') })

test('el código del rack tiene prioridad y las caras aparecen al acercar sin perder la selección', async ({ page }, info) => {
  await page.goto('/deposito')
  const rack = page.locator('svg.plano [data-id="' + IDS.tramos + '"]')
  const codigo = rack.locator('text').filter({ hasText: /^P07-E01$/ })
  const caras = rack.locator('text').filter({ hasText: /^[AB] · / })
  await rack.click()
  await page.evaluate(() => document.fonts.ready.then(() => true))

  async function comprobar(visibles: boolean) {
    await expect(rack).toHaveClass(/elegida/)
    await expect(codigo).toBeVisible()
    const cruces = await codigo.evaluate(el => {
      const c = el.getBoundingClientRect()
      return [...el.closest('[data-id]')!.querySelectorAll('text')]
        .filter(t => /^[AB] · /.test(t.textContent ?? '') && getComputedStyle(t).visibility === 'visible')
        .filter(t => {
          const r = t.parentElement!.querySelector('rect')!.getBoundingClientRect()
          return r.left < c.right && r.right > c.left && r.top < c.bottom && r.bottom > c.top
        }).map(t => t.textContent)
    })
    expect(cruces).toEqual([])
    for (const lado of ['A · 7', 'B · 4']) {
      const cara = caras.filter({ hasText: lado })
      if (visibles) await expect(cara).toBeVisible()
      else await expect(cara).toBeHidden()
    }
  }
  await comprobar(false)
  const zoom = async (deltaY: number) => {
    const antes = await rack.locator('.huella').boundingBox()
    await page.mouse.move(antes!.x + antes!.width / 2, antes!.y + antes!.height / 2)
    // Chromium escala la rueda según la densidad del dispositivo emulado.
    await page.mouse.wheel(0, deltaY * await page.evaluate(() => window.devicePixelRatio))
    await expect.poll(async () => (await rack.locator('.huella').boundingBox())?.width).not.toBe(antes!.width)
  }
  // Cada cara debe aparecer una vez al acercar y ocultarse una vez al alejar.
  const cambios = await rack.evaluateHandle(el => {
    const estados: string[] = []
    const observador = new MutationObserver(eventos => {
      for (const evento of eventos) estados.push((evento.target as Element).getAttribute('visibility')!)
    })
    observador.observe(el, { attributes: true, subtree: true, attributeFilter: ['visibility'] })
    return { estados, observador }
  })
  for (let i = 0; i < 5; i++) await zoom(-300)
  await comprobar(true)
  for (let i = 0; i < 5; i++) await zoom(300)
  await comprobar(false)
  expect(await cambios.evaluate(({ estados, observador }) => {
    observador.disconnect()
    return estados
  })).toEqual(['visible', 'visible', 'hidden', 'hidden'])
  await cambios.dispose()

  if (info.project.name === 'computadora') {
    await page.getByRole('button', { name: 'Girar a la derecha', exact: true }).click()
    await expect(page.locator('#e-giro')).toHaveValue('90')
    await comprobar(false)
    const profundidad = page.locator('#e-prof')
    await profundidad.fill('1,65')
    await profundidad.blur()
    await expect(profundidad).toHaveValue('1,65')
    await comprobar(true)
    await page.getByRole('button', { name: 'Deshacer', exact: true }).click()
    await comprobar(false)
  }
})
