import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { apiDe, guardarPorApi, saldo } from './ayudas'
import { enLaTienda, type PedidoTn } from './tiendaNubeFalsa'
import { abrirPedido, armarPorApi, avisoPedido, BARRAS, campo, detalle, leerEnPedido, llega, revisar } from './pedidos'
import { visible } from './nombres'

/**
 * Los pedidos de Tienda Nube en pantalla. Cada prueba trae su pedido a la tienda falsa (con su número) y usa sus propias
 * ubicaciones de P01-E06, así no dependen del orden.
 */
test.use({ storageState: sesionDe('armador') })

const joma = (talle: string, cantidad: number): PedidoTn['productos'][number] =>
  ({ sku: 'JO002', nombre: `Zapatilla Joma Slam (${talle}, Blanco)`, cantidad, valores: [talle, 'Blanco'] })

test('al conectar entra sólo lo pagado sin embalar, con lo que hay que resolver a la vista', async ({ page }) => {
  const api = await apiDe('admin')
  const { pedidos } = await (await api.get('/api/pedidos')).json() as { pedidos: { numero: number }[] }
  const numeros = pedidos.map(p => p.numero)
  expect(numeros).toContain(1)
  expect(numeros).not.toContain(2) // ya embalado antes de conectar
  expect(numeros).not.toContain(3) // sin pagar
  await page.goto('/pedidos')
  await expect(page.locator('[data-numero="1"]')).toContainText('2 productos por resolver')
  await expect(page.locator('[data-numero="1"]')).toContainText('Envío')
  // Del comprador, sólo el nombre.
  const detalleUno = await detalle(api, (await (await api.get('/api/pedidos')).json()).pedidos.find((p: { numero: number }) => p.numero === 1).id)
  expect(JSON.stringify(detalleUno)).not.toMatch(/ana@ejemplo|5555-0000|Calle Falsa|timbre/)
})

test('lista, detalle y armado: ubicación y producto, frena si no coincide y uno arma a la vez', async ({ page, browser }) => {
  const api = await apiDe('armador')
  await guardarPorApi(api, 'P01-E06-N01-C01', BARRAS.joma415, 3)
  await guardarPorApi(api, 'P01-E06-N01-C02', BARRAS.pelotas, 2)
  const id = await llega({ id: 910101, numero: 101, horas: 5, productos: [joma('41,5', 2), { sku: 'PEL-3', nombre: 'Pelotas x3', cantidad: 1 }] })

  await page.goto('/pedidos')
  const fila = page.locator('[data-numero="101"]')
  await expect(fila).toContainText('5 h')
  await expect(fila).toContainText(/Productos\s*3/)
  await fila.click()
  await expect(page.locator('h1')).toHaveText('Pedido #101')
  const lineaJoma = page.locator('.lineas li[data-sku="JO002"]')
  await expect(lineaJoma).toContainText('41,5 / Blanco')
  await expect(lineaJoma.locator('.ubicacion')).toHaveText([/P01-E06-N01-C01\s*3/])

  await page.getByRole('button', { name: 'Armar este pedido' }).click()
  await expect(campo(page)).toBeVisible()

  // Otra persona no lo puede tomar mientras lo armo.
  const otro = await browser.newContext({ storageState: sesionDe('armador2') })
  const pagina2 = await otro.newPage()
  await abrirPedido(pagina2, id)
  await expect(pagina2.getByText('Lo está armando armador.')).toBeVisible()
  await expect(pagina2.getByRole('button', { name: 'Armar este pedido' })).toHaveCount(0)
  expect((await (await apiDe('armador2')).post(`/api/pedidos/${id}/tomar`)).status()).toBe(409)
  await otro.close()

  await leerEnPedido(page, BARRAS.pelotas)
  await expect(avisoPedido(page)).toHaveText('Primero escaneá la ubicación de donde sacás.')
  await leerEnPedido(page, 'P01-E06-N01-C01')
  await expect(avisoPedido(page)).toContainText('P01-E06-N01-C01:')
  await leerEnPedido(page, BARRAS.bp1028)
  await expect(avisoPedido(page)).toHaveText(`«${BARRAS.bp1028}» no es de este pedido: no lo saques.`)
  await leerEnPedido(page, '*2')
  await expect(avisoPedido(page)).toHaveText('El próximo producto va por 2.')
  await leerEnPedido(page, BARRAS.joma415)
  await expect(avisoPedido(page)).toHaveText('Sacaste 2 × Zapatilla Joma Slam (41,5, Blanco) de P01-E06-N01-C01.')
  await leerEnPedido(page, BARRAS.joma415)
  await expect(avisoPedido(page)).toHaveText(`De «${BARRAS.joma415}» ya se retiró todo lo del pedido.`)
  await leerEnPedido(page, 'P01-E06-N01-C02')
  await leerEnPedido(page, BARRAS.pelotas)
  await expect(avisoPedido(page)).toHaveText('Pedido armado. Listo para el control de embalaje.')
  await expect(page.locator('[data-prueba="estado"]')).toHaveText('Armado')
  expect(await saldo(api, 'P01-E06-N01-C01', BARRAS.joma415)).toBe(1)
  expect(await saldo(api, 'P01-E06-N01-C02', BARRAS.pelotas)).toBe(1)
})

test('embalaje: quien armó no controla; pausa, incidencia, resolución y finalización por otro operario', async ({ browser }) => {
  await guardarPorApi(await apiDe('encargado'), 'P01-E06-N01-C03', BARRAS.joma42, 1)
  const id = await llega({ id: 910102, numero: 102, retiro: true, productos: [joma('42', 1)] })
  await armarPorApi('encargado', id, [['P01-E06-N01-C03', BARRAS.joma42, 1]])

  // Lo armó el encargado: tiene permiso de controlar, pero no lo que armó él.
  const encargado = await browser.newContext({ storageState: sesionDe('encargado') })
  const delEncargado = await encargado.newPage()
  await abrirPedido(delEncargado, id)
  await expect(delEncargado.locator('[data-prueba="quien-armo"]')).toHaveText('Lo armaste vos: lo tiene que controlar otra persona.')
  await expect(campo(delEncargado)).toHaveCount(0)
  await expect(delEncargado.getByRole('button',{name:'Pausar'})).toHaveCount(0)
  await encargado.close()

  // Las incidencias las resuelve otro con permiso: el administrador.
  const admin = await browser.newContext({ storageState: sesionDe('admin') })
  const pagina = await admin.newPage()
  await abrirPedido(pagina, id)
  await pagina.getByRole('button',{name:'Pausar'}).click()
  await expect(pagina.getByRole('button',{name:'Reanudar embalaje'})).toBeVisible()

  const embalador = await browser.newContext({ storageState: sesionDe('embalador') })
  const page = await embalador.newPage()
  await abrirPedido(page, id)
  await expect(page.locator('.nota').first()).toContainText('Retira en el local')
  await page.setViewportSize({width:390,height:844})
  await page.getByRole('button',{name:'Reanudar embalaje'}).click()
  await expect(campo(page)).toBeVisible()
  await leerEnPedido(page, BARRAS.bp1028)
  await expect(avisoPedido(page)).toHaveText(`«${BARRAS.bp1028}» no es de este pedido: sacalo del paquete.`)
  await leerEnPedido(page, BARRAS.joma42)
  await expect(page.locator('.contenido')).toContainText('Total controlado 1 de 1')
  await expect(page.getByRole('button',{name:'Finalizar embalaje'})).toBeDisabled()
  await pagina.reload()
  await pagina.getByLabel('Nota de embalaje').fill('Producto equivocado retirado')
  await pagina.getByRole('button',{name:'Resolver incidencias'}).click()
  await expect(pagina.getByRole('button',{name:'Finalizar embalaje'})).toBeEnabled()
  await admin.close()
  await page.reload()
  await page.getByRole('button',{name:'Finalizar embalaje'}).click()
  await expect(avisoPedido(page)).toHaveText('Embalado y pendiente de despacho.')
  await expect(page.locator('.etiqueta-bulto svg rect').first()).toBeAttached()
  await page.emulateMedia({media:'print'})
  await expect(page.locator('.etiqueta-bulto')).toBeVisible()
  await expect(page.locator('h1')).toBeHidden()
  await page.emulateMedia({media:'screen'})
  await page.setViewportSize({width:390,height:844})
  await page.getByLabel('Transportista',{exact:true}).fill('Correo')
  const salida=page.getByLabel('Escanear pedido o bulto')
  await salida.fill('#102')
  await salida.press('Enter')
  await expect(page.getByText(/Todos los pendientes/)).toBeVisible()
  expect(await page.locator('section.salida').evaluate(s=>s.scrollWidth<=s.clientWidth+1)).toBe(true)
  await page.getByRole('button', { name: 'Confirmar salida física' }).click()
  await expect(avisoPedido(page)).toHaveText('El pedido #102 quedó despachado.')
  await expect(page.locator('[data-prueba="estado"]')).toHaveText('Despachado')
  await expect(page.locator('.historia')).toContainText('Armado por encargado')
  await embalador.close()
})

test('sin emparejar: el encargado elige el artículo y se recuerda por la variante', async ({ browser }) => {
  const id = await llega({ id: 910103, numero: 103, productos: [{ sku: 'GRIP-VAI', nombre: 'Grip Ultra Vainilla', cantidad: 1, variante: 555001 }] })
  const contexto = await browser.newContext({ storageState: sesionDe('encargado') })
  const page = await contexto.newPage()
  await abrirPedido(page, id)
  const linea = page.locator('.lineas li[data-sku="GRIP-VAI"]')
  await expect(linea).toContainText('Sin emparejar')
  await linea.getByRole('button', { name: 'Elegir artículo' }).click()
  const dialogo = page.getByRole('dialog')
  await dialogo.getByLabel('Buscar artículo').fill('ULTRA102')
  await dialogo.getByRole('button', { name: 'Buscar' }).click()
  await dialogo.getByRole('button', { name: /ULTRA102 Vainilla/ }).click()
  await expect(avisoPedido(page)).toHaveText('Listo. Se recuerda para los próximos pedidos con esa variante.')
  await expect(linea).not.toContainText('Sin emparejar')
  await expect(linea).toContainText(`Dux: ${visible('ULTRA102', { color: 'Vainilla' })}`)
  await expect(linea.locator('.ubicacion.sin')).toContainText('Sin ubicar')
  await contexto.close()

  // El siguiente pedido con esa variante llega emparejado.
  const otro = await llega({ id: 910104, numero: 104, productos: [{ sku: 'GRIP-VAI', nombre: 'Grip Ultra Vainilla', cantidad: 2, variante: 555001 }] })
  const d = await detalle(await apiDe('armador'), otro)
  expect(d.lineas[0]).toMatchObject({ estado: 'Emparejada', como: 'Elegido' })
})

test('cancelado después de sacar: avisa y lo sacado vuelve a una ubicación', async ({ page }) => {
  const api = await apiDe('armador')
  await guardarPorApi(api, 'P01-E06-N02-C01', BARRAS.pelotas, 2)
  const pedido: PedidoTn = { id: 910105, numero: 105, productos: [{ sku: 'PEL-3', nombre: 'Pelotas x3', cantidad: 2 }] }
  const id = await llega(pedido)
  await armarPorApi('armador', id, [['P01-E06-N02-C01', BARRAS.pelotas, 1]])
  await enLaTienda({ ...pedido, estado: 'cancelled' })
  await revisar()

  await page.goto('/pedidos?estado=Armando')
  await expect(page.locator('[data-numero="105"]')).toContainText('Hay que devolver')
  await abrirPedido(page, id)
  await expect(page.getByText('Se canceló en Tienda Nube.')).toBeVisible()
  await page.getByRole('button', { name: 'Devolver 1' }).click()
  await page.fill('#d-ubicacion', 'P01-E06-N02-C02')
  await expect(page.locator('#d-cantidad')).toHaveValue('1')
  await page.getByRole('dialog').getByRole('button', { name: 'Devolver' }).click()
  await expect(avisoPedido(page)).toHaveText('Devolviste 1 × Pelotas x3 a P01-E06-N02-C02.')
  expect(await saldo(api, 'P01-E06-N02-C02', BARRAS.pelotas)).toBe(1)
  await expect(page.getByRole('button', { name: /Devolver/ })).toHaveCount(0)
})

test('despachado en Tienda Nube con stock ubicado: no descuenta solo y pregunta de dónde salió', async ({ page }) => {
  const api = await apiDe('armador')
  await guardarPorApi(api, 'P01-E06-N02-C03', BARRAS.bp1028, 1)
  const pedido: PedidoTn = { id: 910106, numero: 106, productos: [{ sku: 'BP1028', nombre: 'Paleta Bullpadel talle 2', cantidad: 1 }] }
  const id = await llega(pedido)
  await enLaTienda({ ...pedido, envio: 'shipped' })
  await revisar()
  expect(await saldo(api, 'P01-E06-N02-C03', BARRAS.bp1028)).toBe(1)

  await page.goto('/pedidos')
  await expect(page.locator('[data-numero="106"]')).toHaveCount(0)
  await page.locator('[data-prueba="filtro-registrar"]').click()
  await expect(page.locator('[data-numero="106"]')).toContainText('Falta registrar de dónde salió')
  await abrirPedido(page, id)
  await expect(page.locator('[data-prueba="sin-registrar"]')).toContainText('ya lo despachó')
  await leerEnPedido(page, 'P01-E06-N02-C03')
  await leerEnPedido(page, BARRAS.bp1028)
  await expect(avisoPedido(page)).toHaveText('Listo: quedó registrado de dónde salió el pedido.')
  await expect(page.locator('[data-prueba="estado"]')).toHaveText('Despachado')
  expect(await saldo(api, 'P01-E06-N02-C03', BARRAS.bp1028)).toBe(0)
})

test('comparación con Dux: suma lo pagado que falta sacar', async ({ browser }) => {
  await llega({ id: 910107, numero: 107, productos: [{ sku: 'BP1027', nombre: 'Paleta Bullpadel talle 1', cantidad: 1 }] })
  const contexto = await browser.newContext({ storageState: sesionDe('encargado') })
  const page = await contexto.newPage()
  await page.goto('/pedidos')
  await page.getByRole('link', { name: 'Comparar con Dux' }).click()
  await expect(page.locator('h1')).toHaveText('Comparación con Dux')
  await page.getByLabel('Buscar').fill('BP1027')
  // Dux 3 + 1 pagado sin sacar = 4 esperados; la diferencia es lo esperado menos lo ubicado (otras pruebas guardan BP1027).
  const fila = page.locator('tr[data-codigo="BP1027"] td')
  await expect(fila.nth(0)).toContainText('Paleta Bullpadel talle 1')
  await expect(fila.nth(0)).not.toContainText('BP1027')
  await expect(fila.nth(1)).toHaveText('3')
  await expect(fila.nth(2)).toHaveText('Pagado sin retirar 1')
  await expect(fila.nth(3)).toHaveText('4')
  await expect(fila.nth(4)).toHaveText(/^\d+$/)
  const ubicado = Number(await fila.nth(4).textContent())
  await expect(fila.nth(5).locator('small')).toHaveText(`Esperado − ubicado ${4 - ubicado > 0 ? '+' : ''}${4 - ubicado}`)
  await contexto.close()
})
