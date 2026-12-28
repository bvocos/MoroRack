import { expect, test, type Page } from '@playwright/test'
import { sesionDe } from './entorno'
import { apiDe, guardarPorApi, saldo } from './ayudas'
import { enLaTienda, type PedidoTn } from './tiendaNubeFalsa'
import { abrirPedido, avisoPedido, enLaBase, leerEnPedido, llega, revisar } from './pedidos'

/**
 * El estado de los pedidos sigue a Tienda Nube: embalado no es «salió»; despachado sin retiro acá pasa a despachado (se
 * cierra solo si no hay stock ubicado, o queda «falta registrar de dónde salió»); los trabados de antes se destraban con la
 * relectura; la lista se actualiza sola. Pedidos 701 a 707, cada uno con su producto del Dux falso (EST-*).
 */
test.use({ storageState: sesionDe('armador') })

const BARRAS = {
  emb: '7790000130001', sin: '7790000130002', con: '7790000130003', reg: '7790000130004', traba: '7790000130005', lista: '7790000130006',
}
const producto = (sku: string): PedidoTn['productos'][number] => ({ sku, nombre: `Producto ${sku}`, cantidad: 1 })
const fila = (page: Page, numero: number) => page.locator(`[data-numero="${numero}"]`)

async function comparacion(codigo: string) {
  const api = await apiDe('admin')
  const r = await api.get(`/api/pedidos/comparacion?tipo=todas&buscar=${codigo}`)
  expect(r.ok()).toBe(true)
  const { filas } = await r.json() as { filas: { codigo: string; pendiente: number; salidaSinRegistrar: number; diferencia: number; conDiferencia: boolean }[] }
  return filas.find(f => f.codigo === codigo)!
}

test('embalado en Tienda Nube: sigue por preparar, con la marca, y se arma normalmente', async ({ page }) => {
  await guardarPorApi(await apiDe('armador'), 'P01-E06-N02-C02', BARRAS.emb, 1)
  const pedido: PedidoTn = { id: 910701, numero: 701, productos: [producto('EST-EMB')] }
  const id = await llega(pedido)
  await enLaTienda({ ...pedido, envio: 'unshipped' })
  await revisar()

  await page.goto('/pedidos')
  await expect(fila(page, 701)).toContainText('Embalado en Tienda Nube')
  await expect(fila(page, 701)).not.toContainText('Falta registrar')
  await abrirPedido(page, id)
  await expect(page.locator('[data-prueba="estado-mororack"]')).toContainText('Por preparar')
  await expect(page.locator('[data-prueba="estado-tienda"]')).toContainText('Embalado')
  await expect(page.locator('[data-prueba="sin-registrar"]')).toHaveCount(0)
  await page.getByRole('button', { name: 'Armar este pedido' }).click()
  await leerEnPedido(page, 'P01-E06-N02-C02')
  await leerEnPedido(page, BARRAS.emb)
  await expect(avisoPedido(page)).toHaveText('Pedido armado. Listo para el control de embalaje.')
  await expect(page.locator('[data-prueba="estado-mororack"]')).toContainText('Armado')
})

test('despachado en Tienda Nube sin stock ubicado: pasa a despachado solo y la comparación da bien', async ({ page }) => {
  const pedido: PedidoTn = { id: 910702, numero: 702, productos: [producto('EST-SIN')] }
  const id = await llega(pedido)
  expect((await comparacion('EST-SIN')).pendiente).toBe(1)
  await enLaTienda({ ...pedido, envio: 'shipped' })
  await revisar()

  await page.goto('/pedidos')
  await expect(page.locator('h1')).toHaveText('Pedidos')
  await expect(fila(page, 702)).toHaveCount(0)
  await page.getByRole('button', { name: /^Despachado/ }).click()
  await expect(fila(page, 702)).toBeVisible()
  await expect(fila(page, 702)).not.toContainText('Falta registrar')
  await abrirPedido(page, id)
  await expect(page.locator('[data-prueba="estado-mororack"]')).toContainText('Despachado')
  await expect(page.locator('[data-prueba="estado-tienda"]')).toContainText('Despachado')
  await expect(page.locator('[data-prueba="sin-registrar"]')).toHaveCount(0)
  const f = await comparacion('EST-SIN')
  expect([f.pendiente, f.salidaSinRegistrar]).toEqual([0, 0])
})

test('despachado con stock ubicado: falta registrar, con su filtro; el encargado lo cierra sin descontar y la comparación da bien', async ({ page, browser }) => {
  // Dux tiene 4 (ya descontó el pagado) y en el depósito hay 4: salió del local.
  const api = await apiDe('encargado')
  await guardarPorApi(api, 'P01-E06-N02-C03', BARRAS.con, 4)
  const pedido: PedidoTn = { id: 910703, numero: 703, productos: [producto('EST-CON')] }
  const id = await llega(pedido)
  await enLaTienda({ ...pedido, envio: 'shipped' })
  await revisar()
  expect(await saldo(api, 'P01-E06-N02-C03', BARRAS.con)).toBe(4)
  const antes = await comparacion('EST-CON')
  expect([antes.pendiente, antes.salidaSinRegistrar, antes.diferencia, antes.conDiferencia]).toEqual([0, 1, 0, true])

  // Quien arma lo ve en el filtro, pero no puede cerrarlo sin descontar.
  await page.goto('/pedidos')
  await page.locator('[data-prueba="filtro-registrar"]').click()
  await expect(page).toHaveURL(/registrar=1/)
  await expect(fila(page, 703)).toContainText('Falta registrar de dónde salió')
  await abrirPedido(page, id)
  await expect(page.locator('[data-prueba="sin-registrar"]')).toContainText('ya lo despachó')
  await expect(page.locator('[data-prueba="cerrar-sin-descontar"]')).toHaveCount(0)

  const contexto = await browser.newContext({ storageState: sesionDe('encargado') })
  const encargado = await contexto.newPage()
  await abrirPedido(encargado, id)
  await encargado.locator('[data-prueba="cerrar-sin-descontar"]').click()
  await encargado.locator('[data-prueba="confirmar-sin-descontar"]').click()
  await expect(encargado.getByText('Escribí el motivo.')).toBeVisible()
  await encargado.locator('#motivo-sin-descontar').fill('Salió del local')
  await encargado.locator('[data-prueba="confirmar-sin-descontar"]').click()
  await expect(avisoPedido(encargado)).toHaveText('El pedido #703 quedó cerrado sin descontar nada del depósito.')
  await expect(encargado.locator('[data-prueba="estado-mororack"]')).toContainText('Despachado')
  await expect(encargado.locator('[data-prueba="sin-registrar"]')).toHaveCount(0)
  await contexto.close()

  expect(await saldo(api, 'P01-E06-N02-C03', BARRAS.con)).toBe(4)
  const despues = await comparacion('EST-CON')
  expect([despues.pendiente, despues.salidaSinRegistrar, despues.diferencia, despues.conDiferencia]).toEqual([0, 0, 0, false])
})

test('despachado con stock ubicado: se registra de qué ubicación salió, sin tomarlo', async ({ page }) => {
  const api = await apiDe('armador')
  await guardarPorApi(api, 'P01-E06-N01-C03', BARRAS.reg, 1)
  const pedido: PedidoTn = { id: 910704, numero: 704, productos: [producto('EST-REG')] }
  const id = await llega(pedido)
  await enLaTienda({ ...pedido, envio: 'delivered' })
  await revisar()

  await abrirPedido(page, id)
  await expect(page.locator('[data-prueba="sin-registrar"]')).toContainText('ya lo entregó')
  await expect(page.locator('[data-prueba="estado-tienda"]')).toContainText('Entregado')
  await leerEnPedido(page, 'P01-E06-N01-C03')
  await leerEnPedido(page, BARRAS.reg)
  await expect(avisoPedido(page)).toHaveText('Listo: quedó registrado de dónde salió el pedido.')
  await expect(page.locator('[data-prueba="estado-mororack"]')).toContainText('Despachado')
  expect(await saldo(api, 'P01-E06-N01-C03', BARRAS.reg)).toBe(0)
})

test('un pedido trabado con la regla anterior, que Tienda Nube no modificó, se destraba con la relectura de cada hora', async ({ page }) => {
  await guardarPorApi(await apiDe('armador'), 'P01-E06-N02-C01', BARRAS.traba, 1)
  const pedido: PedidoTn = { id: 910706, numero: 706, productos: [producto('EST-TRABA')] }
  await llega(pedido)
  // Como lo dejaba la versión anterior: se embaló en Tienda Nube hace dos días y quedó «salió sin registrar».
  await enLaTienda({ ...pedido, envio: 'unshipped', modificadoHace: 47 })
  await enLaBase(`UPDATE "Pedidos" SET "SalioSinRegistrar" = true, "EnvioTienda" = 'unshipped', "ModificadoEnTienda" = now() - interval '48 hours' WHERE "Numero" = 706`)
  await enLaBase(`UPDATE "RevisionesTiendaNube" SET "RelecturaEn" = now()`)

  // La revisión por fecha no lo trae: sigue trabado.
  await revisar()
  await page.goto('/pedidos?registrar=1')
  await expect(fila(page, 706)).toContainText('Falta registrar de dónde salió')

  // Pasó la hora: se relee por Id y vuelve a «por preparar», con la marca de embalado.
  await enLaBase(`UPDATE "RevisionesTiendaNube" SET "RelecturaEn" = now() - interval '2 hours'`)
  await revisar()
  await page.goto('/pedidos')
  await expect(fila(page, 706)).toContainText('Embalado en Tienda Nube')
  await expect(fila(page, 706)).not.toContainText('Falta registrar')
  const [registro] = await enLaBase(`SELECT count(*)::int AS n FROM "RegistrosAuditoria" WHERE "Accion" = 'Destrabado: embalado no es despachado' AND "Descripcion" = 'Pedido 706'`)
  expect(registro.n).toBe(1)
})

test('la lista se actualiza sola cada 30 segundos sin perder filtro, selección ni posición; «Actualizar ahora» lee enseguida', async ({ page }) => {
  await page.clock.install()
  await llega({ id: 910707, numero: 707, productos: [producto('EST-LISTA')] })
  await page.goto('/pedidos')
  await expect(page.locator('[data-prueba="ultima-revision"]')).toContainText('Última revisión')
  await page.getByRole('checkbox', { name: 'Seleccionar pedido 707' }).check()
  await fila(page, 707).scrollIntoViewIfNeeded()
  const posicion = await page.evaluate(() => window.scrollY)

  // Llega otro a Tienda Nube y alguien revisa: a los 30 segundos aparece solo.
  await enLaTienda({ id: 910708, numero: 708, productos: [producto('EST-LISTA')] })
  await revisar()
  await expect(fila(page, 708)).toHaveCount(0)
  await page.clock.runFor(30_000)
  await expect(fila(page, 708)).toBeVisible()
  await expect(page.getByRole('checkbox', { name: 'Seleccionar pedido 707' })).toBeChecked()
  await expect(page.getByRole('button', { name: /^Por preparar/ })).toHaveAttribute('aria-pressed', 'true')
  expect(await page.evaluate(() => window.scrollY)).toBe(posicion)

  // «Actualizar ahora»: lee Tienda Nube sin esperar (si nadie revisó en los últimos 30 segundos).
  await enLaTienda({ id: 910709, numero: 709, productos: [producto('EST-LISTA')] })
  await enLaBase(`UPDATE "RevisionesTiendaNube" SET "UltimaRevisionEn" = now() - interval '1 minute'`)
  await page.locator('[data-prueba="actualizar"]').click()
  await expect(fila(page, 709)).toBeVisible()
  await expect(page.getByRole('checkbox', { name: 'Seleccionar pedido 707' })).toBeChecked()
  await expect(page.locator('[data-prueba="ultima-revision"]')).toContainText('Última revisión recién')
})
