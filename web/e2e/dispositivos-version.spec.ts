import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { avisoVersion, contarCargas, enTiendaNube, irPorMenu, sinArchivoDeTiendaNube } from './version'

/**
 * Se publicó una versión nueva con MoroRack abierto: al cambiar de pantalla, su archivo ya no existe. Pasó el 29/12 en
 * Tienda Nube. En computadora, tablet y celular.
 */
test.use({ storageState: sesionDe('admin') })

test.beforeEach(async ({ page }) => {
  await page.goto('/stock?modo=consultar')
  await expect(page.locator('#s-lectura')).toBeFocused()
})

test('el archivo de otra pantalla da 404: recarga una vez en esa dirección y la pantalla abre', async ({ page }) => {
  const archivo = await sinArchivoDeTiendaNube(page, 1)
  const cargas = contarCargas(page, '/tienda-nube')
  await irPorMenu(page, 'Tienda Nube')
  await enTiendaNube(page)
  expect(archivo.total).toBe(2)
  expect(cargas.total).toBe(1)
  await expect(avisoVersion(page)).toHaveCount(0)
})

test('si después de recargar vuelve a fallar, avisa con un botón y no recarga de nuevo', async ({ page }) => {
  const archivo = await sinArchivoDeTiendaNube(page)
  const cargas = contarCargas(page, '/tienda-nube')
  await irPorMenu(page, 'Tienda Nube')
  const aviso = avisoVersion(page)
  await expect(aviso).toContainText('Hay una versión nueva o se cortó la conexión')
  await expect(page).toHaveURL(/\/tienda-nube$/)
  // Una sola recarga automática: la que pidió el archivo por segunda vez.
  expect(cargas.total).toBe(1)
  expect(archivo.total).toBe(2)
  // Ya se publicó todo: la persona recarga y abre.
  await page.unrouteAll()
  await aviso.getByRole('button', { name: 'Recargar' }).click()
  await enTiendaNube(page)
  expect(cargas.total).toBe(2)
  await expect(aviso).toHaveCount(0)
})

test('sin conexión no recarga: avisa, y al volver la conexión «Recargar» abre la pantalla', async ({ page, context }) => {
  const cargas = contarCargas(page, '/tienda-nube')
  await context.setOffline(true)
  await irPorMenu(page, 'Tienda Nube')
  const aviso = avisoVersion(page)
  await expect(aviso).toContainText('Hay una versión nueva o se cortó la conexión')
  await expect(page).toHaveURL(/\/stock/)
  expect(cargas.total).toBe(0)
  await context.setOffline(false)
  await aviso.getByRole('button', { name: 'Recargar' }).click()
  await enTiendaNube(page)
  expect(cargas.total).toBe(1)
})
