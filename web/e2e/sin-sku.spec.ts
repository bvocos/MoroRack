import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { apiDe, carga, cambiarModo, escanear, filaDe, irAStock } from './ayudas'

test.use({ storageState: sesionDe('armador') })

/**
 * Sin SKU a la vista: se trabaja por nombre y código de barras. SINB-1 y SINB-2 del Dux falso se llaman igual y no tienen
 * código de barras: los distingue la marca. Nadie más los usa.
 */
test('sin SKU a la vista: productos sin código de barras, gemelos que se distinguen y el SKU se puede buscar igual', async ({ page }) => {
  const admin = await apiDe('admin')
  const id = async (codigo: string) =>
    (await (await admin.get('/api/productos', { params: { buscar: codigo } })).json()).articulos[0].id as string
  for (const [codigo, marca] of [['SINB-1', 'Head'], ['SINB-2', 'Bullpadel']] as const)
    expect((await admin.put(`/api/stock/articulos/${await id(codigo)}/clasificacion`, { data: { marca, categoria: 'Accesorios' } })).ok()).toBe(true)

  // Productos: el filtro «Sin código de barras», con cuántos tienen stock, para completarlos en Dux.
  await page.goto('/productos')
  const filtro = page.locator('[data-prueba="sin-barras"]')
  await expect(filtro).toContainText(/Sin código de barras \(\d+ con stock\)/)
  await filtro.click()
  await page.locator('#p-buscar').fill('gemelo sin barras')
  const items = page.locator('main li').filter({ hasText: 'Gemelo Sin Barras' })
  await expect(items).toHaveCount(2)
  await expect(items.first()).toContainText('Sin código de barras')
  await expect(page.locator('main')).not.toContainText('SINB-')

  // Falta ubicar: los dos se ven iguales y la marca los distingue.
  await irAStock(page, 'guardar')
  await carga(page).locator('#c-filtro').fill('gemelo sin barras')
  await expect(filaDe(page, 'SINB-1')).toContainText('Head')
  await expect(filaDe(page, 'SINB-2')).toContainText('Bullpadel')
  await expect(carga(page)).not.toContainText('SINB-')

  // Escribir el SKU sigue funcionando, aunque no se muestre.
  await cambiarModo(page, 'Consultar')
  await escanear(page, 'SINB-1')
  const consulta = page.locator('.consulta')
  await expect(consulta.locator('h2')).toHaveText('Gemelo Sin Barras')
  await expect(consulta).not.toContainText('SINB-1')
})
