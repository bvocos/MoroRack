import { expect, test, type Browser } from '@playwright/test'
import { sesionDe, type Perfil } from './entorno'
import { apiDe, guardarPorApi, idArticulo } from './ayudas'
import { abrirPedido, armarPorApi, avisoPedido, BARRAS, campo, detalle, leerEnPedido, llega } from './pedidos'
import { enLaTienda, type PedidoTn, type ProductoTn } from './tiendaNubeFalsa'

/**
 * Ajustes de pedidos: los pedidos trabados se destraban solos, «nada para preparar» lo cierra una persona, un código de varias
 * variantes lo elige quien embala y quien armó no controla (salvo el administrador). Productos propios del Dux falso
 * (ZAPA-AJ, PALETA-AJ, ARMADO-AJ), ubicaciones P01-E06-N0x con esos productos y pedidos 401 a 408.
 */
test.use({ storageState: sesionDe('armador') })

const AJ = { zapa40: '7790000120601', zapa41: '7790000120602', paleta: '7790000120603', armado: '7790000120604' }
const zapa = (talle: string): ProductoTn => ({ sku: 'ZAPA-AJ', nombre: `Zapatilla Ajustes (${talle}, Negro)`, cantidad: 1, valores: [talle, 'Negro'] })
const paleta: ProductoTn = { sku: 'PALETA-AJ', nombre: 'Paleta Ajustes', cantidad: 1 }
const envio: ProductoTn = { sku: 'ENVIO', nombre: 'Envío a domicilio', cantidad: 1 }
const LUGAR = 'P01-E06-N01-C01'

async function como(browser: Browser, perfil: Perfil) {
  const contexto = await browser.newContext({ storageState: sesionDe(perfil) })
  return { contexto, page: await contexto.newPage() }
}

/** Llega el pedido y el armador saca la paleta: le queda algo trabado (o no). */
async function conPaletaRetirada(p: PedidoTn) {
  await guardarPorApi(await apiDe('armador'), LUGAR, AJ.paleta, 1)
  const id = await llega(p)
  await armarPorApi('armador', id, [[LUGAR, AJ.paleta, 1]])
  return id
}

test('trabado: «No sale del depósito» en lo que faltaba lo pasa a Armado con quien lo armó', async ({ browser }) => {
  const id = await conPaletaRetirada({ id: 910401, numero: 401, productos: [paleta, { sku: 'REGALO-AJ', nombre: 'Regalo sin código', cantidad: 1 }] })
  const { contexto, page } = await como(browser, 'encargado')
  await abrirPedido(page, id)
  await expect(page.locator('[data-prueba="estado"]')).toHaveText('Armando')
  await page.locator('.lineas li[data-sku="REGALO-AJ"]').getByRole('button', { name: 'Elegir artículo' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'No sale del depósito' }).click()
  await expect(page.locator('[data-prueba="estado"]')).toHaveText('Armado')
  await expect(page.locator('.historia')).toContainText('Armado por armador')
  await contexto.close()
})

test('trabado: marcar «No se guarda» de a varios y un cambio en Tienda Nube también lo destraban', async ({ page }) => {
  const encargado = await apiDe('encargado')
  const armado = await idArticulo(encargado, AJ.armado)
  const uno = await conPaletaRetirada({ id: 910402, numero: 402, productos: [paleta, { sku: 'ARMADO-AJ', nombre: 'Armado a Medida', cantidad: 1 }] })
  expect((await detalle(encargado, uno)).estado).toBe('Armando')
  try {
    const r = await encargado.put('/api/stock/articulos/no-se-guarda', { data: { ids: [armado], noSeGuarda: true } })
    expect(r.ok(), await r.text()).toBe(true)
    await abrirPedido(page, uno)
    await expect(page.locator('[data-prueba="estado"]')).toHaveText('Armado')
    await expect(page.locator('.historia')).toContainText('Armado por armador')
  } finally {
    await encargado.put('/api/stock/articulos/no-se-guarda', { data: { ids: [armado], noSeGuarda: false } })
  }

  // En Tienda Nube sacaron del pedido la zapatilla que faltaba.
  const pedido: PedidoTn = { id: 910403, numero: 403, productos: [paleta, zapa('40')] }
  const dos = await conPaletaRetirada(pedido)
  expect((await detalle(encargado, dos)).estado).toBe('Armando')
  await enLaTienda({ ...pedido, productos: [paleta] })
  const admin = await apiDe('admin')
  expect((await admin.post('/api/tiendanube/revisar')).ok()).toBe(true)
  await abrirPedido(page, dos)
  await expect(page.locator('[data-prueba="estado"]')).toHaveText('Armado')
  await expect(page.locator('.historia')).toContainText('Armado por armador')
})

test('nada para preparar: sólo ENVIO lo cierra el encargado; un producto real más ENVIO se arma y se controla', async ({ browser }) => {
  const soloEnvio = await llega({ id: 910404, numero: 404, productos: [envio] })
  const armador = await como(browser, 'armador')
  await armador.page.goto('/pedidos')
  await expect(armador.page.locator('[data-numero="404"]')).toContainText('Nada para preparar')
  await abrirPedido(armador.page, soloEnvio)
  await expect(armador.page.getByText('Nada para preparar: lo cierra el encargado.')).toBeVisible()
  await expect(armador.page.locator('[data-prueba="cerrar"]')).toHaveCount(0)

  const encargado = await como(browser, 'encargado')
  await abrirPedido(encargado.page, soloEnvio)
  await encargado.page.locator('[data-prueba="cerrar"]').click()
  await expect(avisoPedido(encargado.page)).toHaveText('El pedido #404 quedó cerrado: no había nada para preparar.')
  await expect(encargado.page.locator('[data-prueba="estado"]')).toHaveText('Despachado')
  await encargado.contexto.close()

  // Paleta + ENVIO: el envío no se saca del estante, la paleta sí; después se controla y se despacha.
  await guardarPorApi(await apiDe('armador'), LUGAR, AJ.paleta, 1)
  const conEnvio = await llega({ id: 910405, numero: 405, productos: [paleta, envio] })
  await abrirPedido(armador.page, conEnvio)
  await expect(armador.page.locator('[data-prueba="nada-para-preparar"]')).toHaveCount(0)
  await armador.page.getByRole('button', { name: 'Armar este pedido' }).click()
  await leerEnPedido(armador.page, LUGAR)
  await leerEnPedido(armador.page, AJ.paleta)
  await expect(avisoPedido(armador.page)).toHaveText('Pedido armado. Listo para el control de embalaje.')
  await armador.contexto.close()

  const embalador = await como(browser, 'embalador')
  await abrirPedido(embalador.page, conEnvio)
  await leerEnPedido(embalador.page, AJ.paleta)
  await expect(embalador.page.locator('.contenido')).toContainText('Total controlado 1 de 1')
  await embalador.page.getByRole('button', { name: 'Finalizar embalaje' }).click()
  await expect(avisoPedido(embalador.page)).toHaveText('Embalado y pendiente de despacho.')
  await embalador.contexto.close()
})

test('código compartido en el embalaje: el embalador elige la variante, sin incidencia; lo ajeno sí es incidencia', async ({ browser }) => {
  const api = await apiDe('armador')
  await guardarPorApi(api, 'P01-E06-N01-C02', AJ.zapa40, 1)
  await guardarPorApi(api, 'P01-E06-N01-C02', AJ.zapa41, 1)
  const id = await llega({ id: 910406, numero: 406, productos: [zapa('40'), zapa('41')] })
  await armarPorApi('armador', id, [['P01-E06-N01-C02', AJ.zapa40, 1], ['P01-E06-N01-C02', AJ.zapa41, 1]])

  const { contexto, page } = await como(browser, 'embalador')
  await abrirPedido(page, id)
  await leerEnPedido(page, 'ZAPA-AJ')
  await expect(avisoPedido(page)).toContainText('elegí cuál estás embalando')
  const opciones = page.locator('[data-prueba="elegir-variante"]')
  await expect(opciones.getByRole('button', { name: /^ZAPA-AJ · Talle \d+ · Negro/ })).toHaveText(['ZAPA-AJ · Talle 40 · Negro (faltan 1)', 'ZAPA-AJ · Talle 41 · Negro (faltan 1)'])
  await expect(page.getByText('Incidencias pendientes de resolución')).toHaveCount(0)
  await opciones.getByRole('button', { name: /Talle 41/ }).click()
  const controlado = (talle: string) => new RegExp(`\\(${talle}, Negro\\) En este bulto 1 · Total controlado 1 de 1`)
  await expect(page.locator('.contenido')).toContainText(controlado('41'))
  await expect(opciones).toHaveCount(0)
  // Queda una sola variante con ese código: entra directo.
  await leerEnPedido(page, 'ZAPA-AJ')
  await expect(page.locator('.contenido')).toContainText(controlado('40'))
  await expect(page.getByRole('button', { name: 'Finalizar embalaje' })).toBeEnabled()
  await expect(page.getByText('Incidencias pendientes de resolución')).toHaveCount(0)
  // Un producto que no es del pedido sigue siendo incidencia.
  await leerEnPedido(page, BARRAS.bp1028)
  await expect(avisoPedido(page)).toHaveText(`«${BARRAS.bp1028}» no es de este pedido: sacalo del paquete.`)
  await expect(page.getByText('Incidencias pendientes de resolución')).toBeVisible()
  await contexto.close()
})

test('quien armó no controla: el encargado no ve el control; el administrador sí puede y queda registrado', async ({ browser }) => {
  await guardarPorApi(await apiDe('encargado'), LUGAR, AJ.paleta, 2)
  const delEncargado = await llega({ id: 910407, numero: 407, productos: [paleta] })
  await armarPorApi('encargado', delEncargado, [[LUGAR, AJ.paleta, 1]])
  const encargado = await como(browser, 'encargado')
  await abrirPedido(encargado.page, delEncargado)
  await expect(encargado.page.locator('[data-prueba="quien-armo"]')).toHaveText('Lo armaste vos: lo tiene que controlar otra persona.')
  await expect(campo(encargado.page)).toHaveCount(0)
  await expect(encargado.page.getByRole('button', { name: 'Pausar' })).toHaveCount(0)
  const r = await (await apiDe('encargado')).post(`/api/pedidos/${delEncargado}/controles`, { data: { codigo: AJ.paleta } })
  expect(r.status()).toBe(409)
  expect((await r.json()).motivo).toBe('quienArmo')
  await encargado.contexto.close()

  const delAdmin = await llega({ id: 910408, numero: 408, productos: [paleta] })
  await armarPorApi('admin', delAdmin, [[LUGAR, AJ.paleta, 1]])
  const admin = await como(browser, 'admin')
  await abrirPedido(admin.page, delAdmin)
  await expect(admin.page.locator('[data-prueba="quien-armo"]')).toContainText('Como sos administrador podés controlarlo, y queda registrado.')
  await leerEnPedido(admin.page, AJ.paleta)
  await admin.page.getByRole('button', { name: 'Finalizar embalaje' }).click()
  await expect(avisoPedido(admin.page)).toHaveText('Embalado y pendiente de despacho.')
  await expect(admin.page.getByText('lo había armado la misma persona: quedó registrado')).toBeVisible()
  await admin.contexto.close()
})
