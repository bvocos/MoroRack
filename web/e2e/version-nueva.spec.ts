import { expect, test, type Page } from '@playwright/test'
import { sesionDe } from './entorno'
import { apiDe, aviso, enUbicacion, escanear, esPostMovimientos, irAStock, saldo } from './ayudas'
import { IDS } from './plano'
import { avisoVersion, contarCargas, irPorMenu, sinArchivoDeTiendaNube } from './version'

/**
 * Versión nueva con trabajo sin terminar: no se recarga sola, avisa qué se perdería y la persona sigue donde estaba.
 * Ninguna guarda nada. Los conteos («Contar todo» y el cíclico) van en un diálogo que tapa el menú: no se puede cambiar
 * de pantalla con uno abierto, y su protección la cubre src/version.test.ts.
 */
test.use({ storageState: sesionDe('admin') })

async function fallaYAvisa(page: Page, desde: RegExp, queSePierde: string) {
  await sinArchivoDeTiendaNube(page)
  const cargas = contarCargas(page, '/tienda-nube')
  await irPorMenu(page, 'Tienda Nube')
  const avisoNuevo = avisoVersion(page)
  await expect(avisoNuevo).toContainText('Hay una versión nueva o se cortó la conexión')
  await expect(avisoNuevo.locator('[data-prueba="version-pendiente"]')).toContainText(`No se recargó para no perder ${queSePierde}`)
  await expect(page).toHaveURL(desde)
  expect(cargas.total).toBe(0)
  await avisoNuevo.getByRole('button', { name: 'Seguir acá' }).click()
  await expect(avisoNuevo).toHaveCount(0)
}

test('plano con cambios sin guardar', async ({ page }) => {
  await page.goto('/deposito')
  await page.locator(`[data-id="${IDS.rack}"]`).click()
  const x = page.locator('#e-x')
  await x.fill('1,6')
  await x.blur()
  const guardar = page.getByRole('button', { name: 'Guardar', exact: true })
  await expect(guardar).toBeEnabled()
  // El plano pregunta antes de salir; aunque se acepte, la pantalla no llega a cambiar y no se pierde nada.
  page.once('dialog', d => void d.accept())
  await fallaYAvisa(page, /\/deposito$/, 'cambios sin guardar en el plano')
  await expect(x).toHaveValue('1,6')
  await expect(guardar).toBeEnabled()
})

test('lecturas de la pistola sin confirmar', async ({ page }) => {
  const LUGAR = 'P01-E03-N03-C01', PELOTAS = '7790000000003'
  const antes = await saldo(await apiDe('admin'), LUGAR, PELOTAS)
  await irAStock(page, 'guardar')
  await enUbicacion(page, LUGAR)
  await page.route(u => esPostMovimientos(u), r => r.request().method() === 'POST' ? r.abort('internetdisconnected') : r.fallback())
  await escanear(page, PELOTAS)
  await expect(aviso(page)).toContainText('No hay conexión', { timeout: 20_000 })
  await fallaYAvisa(page, /\/stock/, 'lecturas de la pistola sin enviar o sin confirmar')
  await expect(page.getByRole('button', { name: 'Reintentar' }).first()).toBeVisible()
  expect(await saldo(await apiDe('admin'), LUGAR, PELOTAS)).toBe(antes)
})

