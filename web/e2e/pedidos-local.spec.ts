import { expect, test, type Browser } from '@playwright/test'
import { sesionDe, type Perfil } from './entorno'
import { apiDe, guardarPorApi, idArticulo } from './ayudas'
import { abrirPedido, avisoPedido, detalle, leerEnPedido, llega, revisar } from './pedidos'
import { enLaTienda, type PedidoTn, type ProductoTn } from './tiendaNubeFalsa'

/**
 * «Sale del local»: un producto marcado Local se saca del local sin movimientos del depósito, con cantidad; cuenta como
 * retirado, se deshace antes del control y, si el pedido se cancela, se confirma que volvió. Producto propio del Dux falso
 * (LOCAL-SL, Dux −1), la ubicación P01-E06-N01-C03 y los pedidos 501 a 503.
 */
test.use({ storageState: sesionDe('armador') })

const BARRAS = '7790000120701'
const LUGAR = 'P01-E06-N01-C03'
const delLocal = (cantidad: number): ProductoTn => ({ sku: 'LOCAL-SL', nombre: 'Muñequera del Local', cantidad })
const linea = (page: import('@playwright/test').Page, sku: string) => page.locator(`.lineas li[data-sku="${sku}"]`)
const esLocal = (u: URL) => /\/api\/pedidos\/[^/]+\/lineas\/[^/]+\/local$/.test(u.pathname)

async function como(browser: Browser, perfil: Perfil) {
  const contexto = await browser.newContext({ storageState: sesionDe(perfil) })
  return { contexto, page: await contexto.newPage() }
}

test.beforeAll(async () => {
  const encargado = await apiDe('encargado')
  const r = await encargado.put('/api/stock/articulos/local', { data: { ids: [await idArticulo(encargado, BARRAS)], enLocal: true } })
  expect(r.ok(), await r.text()).toBe(true)
})

test('parte del depósito y parte del local: un corte de wifi no lo cuenta dos veces, avisa por Dux y se deshace antes del control', async ({ page }) => {
  await guardarPorApi(await apiDe('armador'), LUGAR, BARRAS, 1)
  const id = await llega({ id: 910501, numero: 501, productos: [delLocal(4)] })
  await abrirPedido(page, id)
  await expect(linea(page, 'LOCAL-SL').locator('[data-prueba="local-sale"]')).toHaveCount(0)
  await page.getByRole('button', { name: 'Armar este pedido' }).click()
  await leerEnPedido(page, LUGAR)
  await leerEnPedido(page, BARRAS)

  await linea(page, 'LOCAL-SL').locator('[data-prueba="local-sale"]').click()
  const dialogo = page.locator('[data-prueba="dialogo-local"]')
  await expect(dialogo).toContainText('faltan 3')
  await expect(page.locator('#l-cantidad')).toHaveValue('3')
  // La primera respuesta se pierde (el servidor la procesó): el reintento lleva el mismo identificador.
  let cortes = 0
  await page.route(u => esLocal(u), async route => {
    if (cortes++ === 0) { await route.fetch(); await route.abort('internetdisconnected') } else await route.continue()
  })
  await dialogo.getByRole('button', { name: 'Salió del local' }).click()
  await expect(avisoPedido(page)).toContainText('Salió del local 3 × Muñequera del Local.')
  await expect(avisoPedido(page)).toContainText('Según Dux en el local hay 2, y salen 3. Revisá Dux.')
  expect(cortes).toBe(2)
  await page.unroute(u => esLocal(u))
  await expect(page.locator('[data-prueba="estado"]')).toHaveText('Armado')
  await expect(linea(page, 'LOCAL-SL').locator('[data-prueba="del-local"]')).toHaveText('Salió del local: 3')
  const armado = await detalle(await apiDe('armador'), id)
  expect(armado.lineas[0]).toMatchObject({ retirado: 4, delLocal: 3, falta: 0 })

  // Todavía no se controló: se deshace y vuelve a armarse.
  await linea(page, 'LOCAL-SL').locator('[data-prueba="local-deshacer"]').click()
  await expect(page.locator('#l-cantidad')).toHaveValue('3')
  await dialogo.getByRole('button', { name: 'Deshacer' }).click()
  await expect(avisoPedido(page)).toHaveText('Se deshizo la salida del local de 3 × Muñequera del Local.')
  await expect(page.locator('[data-prueba="estado"]')).toHaveText('Armando')
  await expect(linea(page, 'LOCAL-SL').locator('[data-prueba="del-local"]')).toHaveCount(0)
})

test('se canceló después de salir del local: se confirma que volvió al local', async ({ page }) => {
  const pedido: PedidoTn = { id: 910502, numero: 502, productos: [delLocal(1)] }
  const id = await llega(pedido)
  const api = await apiDe('armador')
  expect((await api.post(`/api/pedidos/${id}/tomar`)).ok()).toBe(true)
  const lineaId = (await detalle(api, id)).lineas[0].id
  const r = await api.post(`/api/pedidos/${id}/lineas/${lineaId}/local`, { data: { cantidad: 1, idLectura: crypto.randomUUID() } })
  expect(r.ok(), await r.text()).toBe(true)
  await enLaTienda({ ...pedido, estado: 'cancelled' })
  await revisar()

  await abrirPedido(page, id)
  await expect(page.getByText('Volvió al local', { exact: false }).first()).toBeVisible()
  await linea(page, 'LOCAL-SL').locator('[data-prueba="local-volver"]').click()
  await page.locator('[data-prueba="dialogo-local"]').getByRole('button', { name: 'Volvió al local' }).click()
  await expect(avisoPedido(page)).toHaveText('Volvió al local 1 × Muñequera del Local.')
  await expect(linea(page, 'LOCAL-SL').locator('[data-prueba="local-volver"]')).toHaveCount(0)
})

test('salió sin registrar: se dice que salió del local y, al marcar lo demás «No sale del depósito», queda despachado', async ({ browser, page }) => {
  // El regalo viene sin SKU: no se sabe de dónde salió y lo decide una persona (con un código sin stock ubicado se cerraría solo).
  const pedido: PedidoTn = { id: 910503, numero: 503, productos: [delLocal(1), { sku: null, nombre: 'Regalo sin código', cantidad: 1 }] }
  const id = await llega(pedido)
  await enLaTienda({ ...pedido, envio: 'shipped' })
  await revisar()

  await abrirPedido(page, id)
  await linea(page, 'LOCAL-SL').locator('[data-prueba="local-sale"]').click()
  await page.locator('[data-prueba="dialogo-local"]').getByRole('button', { name: 'Salió del local' }).click()
  await expect(avisoPedido(page)).toContainText('Salió del local 1 × Muñequera del Local.')
  await expect(linea(page, 'LOCAL-SL').locator('[data-prueba="del-local"]')).toHaveText('Salió del local: 1')

  const { contexto, page: encargado } = await como(browser, 'encargado')
  await abrirPedido(encargado, id)
  await encargado.locator('.lineas li').filter({ hasText: 'Regalo sin código' }).getByRole('button', { name: 'Elegir artículo' }).click()
  await encargado.getByRole('dialog').getByRole('button', { name: 'No sale del depósito' }).click()
  await expect(encargado.locator('[data-prueba="estado"]')).toHaveText('Despachado')
  await expect(encargado.locator('.historia')).toContainText('Armado por armador')
  await contexto.close()
})
