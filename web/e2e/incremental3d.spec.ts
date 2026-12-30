import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { IDS } from './plano'

test.use({ storageState: sesionDe('encargado') })

test('editar en 3D y deshacer conserva la escena y el rack seleccionado', async ({ page }) => {
  const boton = (name: string) => page.getByRole('button', { name, exact: true })
  const medir = () => page.evaluate(() => {
    const m = (window as unknown as { __vista3d: { armados: number; dibujos: number; matrizUbicacion(codigo: string): Float32Array } }).__vista3d
    const matriz = (codigo: string) => Array.from(m.matrizUbicacion(codigo))
    return { armados: m.armados, dibujos: m.dibujos, rack: matriz('P01-E01-N01-C01'), otro: matriz('P01-E02-N01-C01') }
  })
  await page.goto('/deposito')
  await page.locator('[data-id="' + IDS.rack + '"]').click()
  await boton('3D').click()
  const ficha = page.locator('.vista3d .ficha')
  await expect(ficha).toContainText('P01-E01')
  const inicial = await medir()
  const y = page.locator('#e-y')
  await y.fill('3')
  await y.blur()
  await expect.poll(async () => (await medir()).dibujos).toBeGreaterThan(inicial.dibujos)
  const movido = await medir()
  expect(movido.rack[14]! - inicial.rack[14]!).toBeCloseTo(1, 5)
  await boton('Girar a la derecha').click()
  expect((await medir()).rack).not.toEqual(movido.rack)
  await boton('Deshacer').click()
  await expect(y).toHaveValue('3')
  await expect(ficha).toContainText('P01-E01')
  await expect(boton('Guardar')).toBeEnabled()
  const restaurado = await medir()
  expect(restaurado.rack).toEqual(movido.rack)
  expect(restaurado.otro).toEqual(inicial.otro)
  expect(restaurado.armados).toBe(inicial.armados)
})
