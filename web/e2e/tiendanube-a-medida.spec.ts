import { expect, test, type Page } from '@playwright/test'
import { sesionDe } from './entorno'
import {
  NOMBRE_TIENDA_FALSA, OTRA_TIENDA_FALSA, TIENDA_FALSA, TOKEN_A_MEDIDA, TOKEN_A_MEDIDA_NUEVO, TOKEN_OTRA_TIENDA, TOKEN_SIN_PRODUCTOS, TOKENS_TN_FALSOS, URL_TN,
} from './tiendaNubeFalsa'

/**
 * La conexión con una aplicación a medida (número de tienda y token), contra la tienda falsa. Empieza conectada por OAuth
 * (como la deja preparar.ts) y termina conectada y activa con un token a medida: las pruebas de pedidos siguen andando.
 */
test.use({ storageState: sesionDe('admin') })

/** Revoca un token en la tienda falsa, o lo vuelve a aceptar. */
async function token(valor: string, activo: boolean) {
  const r = await fetch(`${URL_TN}/__tokens`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ token: valor, activo }) })
  if (!r.ok) throw new Error(`Tienda falsa: ${r.status}`)
}

async function probar(page: Page, tienda: string, valor: string) {
  await page.locator('#tn-tienda').fill(tienda)
  await page.locator('#tn-token').fill(valor)
  await page.getByRole('button', { name: 'Probar el token' }).click()
}

const cantidadDePedidos = async (page: Page) => ((await (await page.request.get('/api/pedidos')).json()) as { pedidos: unknown[] }).pedidos.length

test('prueba el token antes de guardarlo, frena lo que no sirve y lo reemplaza sin perder pedidos ni mostrarlo', async ({ page }) => {
  // Todo lo que responde la API, para revisar al final que ningún token haya vuelto.
  const respuestas: Promise<string>[] = []
  page.on('response', r => { if (new URL(r.url()).pathname.startsWith('/api/')) respuestas.push(r.text().catch(() => '')) })
  await token(TOKEN_A_MEDIDA, true)
  const pedidos = await cantidadDePedidos(page)
  expect(pedidos).toBeGreaterThan(0)

  await page.goto('/tienda-nube')
  await expect(page.getByRole('heading', { name: /^1\. / })).toBeVisible()
  // Conectada por OAuth, muestra esa opción; la aplicación a medida está a un toque.
  const aMedida = page.locator('[data-prueba="a-medida"]')
  if (!(await aMedida.isVisible())) await page.getByRole('button', { name: 'Usar una aplicación a medida (recomendado)' }).click()
  await expect(aMedida).toBeVisible()
  if (await aMedida.locator('[data-prueba="conectada"]').isVisible()) await page.getByRole('button', { name: 'Reemplazar el token' }).click()
  // En este modo no se piden App ID ni Client Secret, ni se muestran las direcciones del portal.
  await expect(page.locator('#tn-app')).toHaveCount(0)
  await expect(page.locator('#tn-secreto')).toHaveCount(0)
  await expect(page.getByText('/api/tiendanube/callback')).toHaveCount(0)

  const error = page.locator('[data-prueba="error-token"]')
  await probar(page, String(TIENDA_FALSA), 'token-a-medida-e2e-que-no-existe')
  await expect(error).toContainText('rechazó el token')
  await probar(page, String(TIENDA_FALSA), TOKEN_SIN_PRODUCTOS)
  await expect(error).toContainText('le falta el permiso «lectura de productos» (read_products)')
  await probar(page, String(OTRA_TIENDA_FALSA), TOKEN_OTRA_TIENDA)
  await expect(error).toContainText(`MoroRack está conectado a`)
  await expect(error).toContainText('No se guardó nada.')

  // El bueno: muestra el nombre para confirmar. Es la misma tienda: reemplaza al de OAuth sin perder nada.
  await probar(page, String(TIENDA_FALSA), TOKEN_A_MEDIDA)
  await expect(error).toHaveCount(0)
  await expect(page.locator('[data-prueba="probada"]')).toContainText(`El token funciona y es de ${NOMBRE_TIENDA_FALSA} (tienda ${TIENDA_FALSA}`)
  await page.getByRole('button', { name: 'Sí, es esta tienda: guardar' }).click()
  await expect(page.getByText('Token reemplazado').first()).toBeVisible()
  await expect(aMedida.locator('[data-prueba="conectada"]')).toContainText(`Conectada a ${NOMBRE_TIENDA_FALSA} (tienda ${TIENDA_FALSA}) con una aplicación a medida`)
  await expect(aMedida.locator('[data-prueba="conectada"]')).toContainText(`Token terminado en ${TOKEN_A_MEDIDA.slice(-4)}`)
  const activa = page.locator('[data-prueba="activa"]')
  await expect(activa).toContainText('no hay webhooks')
  expect(await cantidadDePedidos(page)).toBe(pedidos)

  // Sin webhooks: la revisión es la fuente. Se ve la hora de la última, y no avisa atraso.
  await page.getByRole('button', { name: 'Revisar ahora' }).click()
  await expect(page.getByText('Revisado').first()).toBeVisible()
  await expect(page.locator('[data-prueba="revisiones"]')).toContainText('Última exitosa')
  await expect(page.locator('[data-prueba="atrasada"]')).toHaveCount(0)
  expect(await (await fetch(`${URL_TN}/__webhooks`)).json()).toEqual([])

  // Lo revocan en Tienda Nube: avisa que hay que cargar uno nuevo.
  await token(TOKEN_A_MEDIDA, false)
  await page.getByRole('button', { name: 'Revisar ahora' }).click()
  await expect(page.getByText('Cargá uno nuevo').first()).toBeVisible()
  await page.reload()
  await expect(page.getByText('Tienda Nube rechazó el token: es inválido o lo revocaron. Cargá uno nuevo')).toBeVisible()

  // El reemplazo: siguen los pedidos y la lectura activa; la próxima revisión anda.
  await page.getByRole('button', { name: 'Reemplazar el token' }).click()
  await page.locator('#tn-token').fill(TOKEN_A_MEDIDA_NUEVO)
  await page.getByRole('button', { name: 'Probar el token' }).click()
  await expect(page.locator('[data-prueba="probada"]')).toContainText(NOMBRE_TIENDA_FALSA)
  await page.getByRole('button', { name: 'Sí, es esta tienda: guardar' }).click()
  await expect(aMedida.locator('[data-prueba="conectada"]')).toContainText(`Token terminado en ${TOKEN_A_MEDIDA_NUEVO.slice(-4)}`)
  await expect(activa).toBeVisible()
  await page.getByRole('button', { name: 'Revisar ahora' }).click()
  await expect(page.getByText('Cargá uno nuevo')).toHaveCount(0)
  expect(await cantidadDePedidos(page)).toBe(pedidos)

  const html = await page.content()
  const textos = await Promise.all(respuestas)
  expect(textos.length).toBeGreaterThan(5)
  for (const t of TOKENS_TN_FALSOS) {
    expect(html).not.toContain(t)
    for (const r of textos) expect(r).not.toContain(t)
  }
})
