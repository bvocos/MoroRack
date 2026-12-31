import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { SECRETO_TN_FALSO, TOKENS_TN_FALSOS } from './tiendaNubeFalsa'

/**
 * La conexión desde la pantalla, contra la tienda falsa. Termina como empezó (conectada y activa): las otras pruebas de
 * pedidos cuentan con eso.
 */
test.use({ storageState: sesionDe('admin') })

test('una vuelta de Tienda Nube con un state inválido avisa y no conecta', async ({ page }) => {
  await page.goto('/api/tiendanube/callback?code=cualquiera&state=inventado')
  await expect(page).toHaveURL(/\/tienda-nube$/)
  await expect(page.locator('[data-prueba="vuelta"]')).toContainText('La autorización venció, ya se usó o se inició desde otra sesión.')
})

test('desconectar, volver a conectar, diagnosticar y activar, sin mostrar el secreto ni el token', async ({ page }) => {
  page.on('dialog', d => void d.accept())
  await page.goto('/tienda-nube')
  await expect(page.getByRole('heading', { name: /^1\. / })).toBeVisible()
  // OAuth es la alternativa: si quedó conectada con una aplicación a medida, se elige a mano y se reemplaza.
  if (await page.locator('[data-prueba="a-medida"]').isVisible()) {
    // Reconectar la misma tienda no apaga la lectura: se pausa, para ver que activar pide el diagnóstico nuevo.
    await page.getByRole('button', { name: 'Pausar' }).click()
    await expect(page.getByRole('button', { name: 'Activar' })).toBeVisible()
    await page.getByRole('button', { name: 'Usar una aplicación del portal de socios (OAuth)' }).click()
    await expect(page.getByText('Ahora está conectada con una aplicación a medida.')).toBeVisible()
  } else {
    await expect(page.locator('[data-prueba="conectada"]')).toContainText('4242')
    await page.getByRole('button', { name: 'Desconectar' }).click()
    await expect(page.locator('[data-prueba="conectada"]')).toHaveCount(0)
  }
  await expect(page.getByText('/api/tiendanube/callback')).toBeVisible()
  await page.getByRole('button', { name: 'Conectar', exact: true }).click()
  // Va a la tienda falsa, que autoriza y vuelve al callback.
  await expect(page.locator('[data-prueba="vuelta"]')).toHaveText('La tienda quedó conectada. Ahora hacé el diagnóstico.')
  await expect(page).toHaveURL(/\/tienda-nube$/)
  await expect(page.locator('[data-prueba="conectada"]')).toContainText('read_orders')

  // El diagnóstico anterior es de antes de esta conexión: hay que hacerlo de nuevo para activar.
  await expect(page.getByText('Es de antes de la última conexión')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Activar' })).toBeDisabled()
  await page.getByRole('button', { name: 'Hacer el diagnóstico' }).click()
  const diagnostico = page.locator('[data-prueba="diagnostico"]')
  await expect(diagnostico.getByText('Es de antes de la última conexión')).toHaveCount(0)
  await expect(diagnostico.locator('[data-prueba="sin-emparejar"]', { hasText: 'ZZZ-999' })).toBeVisible()
  await expect(diagnostico).toContainText('KIT-1')
  await expect(diagnostico).not.toContainText('Ana Compradora')

  await page.getByRole('button', { name: 'Activar' }).click()
  await expect(page.locator('[data-prueba="activa"]')).toBeVisible()
  await page.getByRole('button', { name: 'Revisar ahora' }).click()
  await expect(page.getByText('Revisado')).toBeVisible()

  const html = await page.content()
  expect(html).not.toContain(SECRETO_TN_FALSO)
  for (const t of TOKENS_TN_FALSOS) expect(html).not.toContain(t)
  await expect(page.getByText(`terminado en ${SECRETO_TN_FALSO.slice(-4)}`)).toBeVisible()
})

test('sólo el administrador ve la conexión', async ({ browser }) => {
  const contexto = await browser.newContext({ storageState: sesionDe('encargado') })
  const page = await contexto.newPage()
  await page.goto('/tienda-nube')
  await expect(page).toHaveURL(/\/$/)
  await expect(page.getByRole('navigation', { name: 'Principal' })).not.toContainText('Tienda Nube')
  await expect(page.getByRole('navigation', { name: 'Principal' })).toContainText('Pedidos')
  expect((await page.request.get('/api/tiendanube')).status()).toBe(403)
  await contexto.close()
})
