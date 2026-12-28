import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { apiDe } from './ayudas'
import { abrirPedido, detalle, llega, revisar } from './pedidos'
import { enLaTienda, type ProductoTn } from './tiendaNubeFalsa'

/**
 * Tienda Nube: retiro en el local contra sucursal del correo (siempre con el nombre de la forma de entrega), lo embalado en
 * parte no es «ya embalado», resolver desde el diagnóstico lo que no se empareja, traer un pedido por número y por qué no
 * hay pedidos. Datos inventados: pedidos 601 a 606 y el producto SERIE-TN del Dux falso.
 */
test.use({ storageState: sesionDe('admin') })

const paleta: ProductoTn = { sku: 'PALETA-AJ', nombre: 'Paleta Ajustes', cantidad: 1 }

test('retiro en el local y sucursal del correo, con el nombre; lo embalado en parte entra para preparar', async ({ page }) => {
  const local = await llega({ id: 910601, numero: 601, entrega: 'local', productos: [paleta] })
  await llega({ id: 910602, numero: 602, entrega: 'sucursal', productos: [paleta] })
  const parcial = await llega({ id: 910603, numero: 603, envio: 'partially_packed', productos: [paleta] })
  expect((await detalle(await apiDe('admin'), parcial)).salioSinRegistrar).toBe(false)

  await page.goto('/pedidos')
  await expect(page.locator('[data-numero="601"] .ent')).toContainText('Retira · Empire Padel')
  await expect(page.locator('[data-numero="602"] .ent')).toContainText('Envío · Punto de retiro')
  await expect(page.locator('[data-numero="603"]')).toBeVisible()
  await abrirPedido(page, local)
  await expect(page.locator('[data-prueba="entrega"]')).toHaveText('Retira en el local · Empire Padel')

  await page.goto('/tienda-nube')
  await page.getByRole('button', { name: 'Hacer el diagnóstico' }).click()
  const entregas = page.locator('[data-prueba="entregas"]')
  await expect(entregas.locator('tr', { hasText: 'Empire Padel' }).first()).toContainText('Retiro en el local')
  await expect(entregas.locator('tr', { hasText: 'Punto de retiro' })).toContainText('Envío')
  await expect(entregas.locator('tr', { hasText: 'Punto de retiro' })).toContainText('transportista api')
  await expect(page.locator('[data-prueba="diagnostico"]')).toContainText('Embalados o despachados en parte')
})

test('desde el diagnóstico se elige el artículo de una variante, con la sugerencia, y se aplica al pedido abierto', async ({ page }) => {
  const id = await llega({ id: 910604, numero: 604, productos: [{ sku: 'SERIE-TN', nombre: 'Paleta Serie Blue', cantidad: 1, variante: 96041 }] })
  expect((await detalle(await apiDe('admin'), id)).lineas[0].estado).toBe('SinEmparejar')

  await page.goto('/tienda-nube')
  await page.getByRole('button', { name: 'Hacer el diagnóstico' }).click()
  const fila = page.locator('[data-prueba="sin-emparejar"][data-variante="96041"]')
  await expect(fila).toContainText('Paleta Serie Blue')
  await expect(fila.locator('tbody tr')).toHaveCount(3)
  const azul = fila.locator('tbody tr', { hasText: 'Azul' })
  await expect(azul).toContainText('Sugerido')
  await expect(fila.locator('tbody tr', { hasText: 'Rojo' })).not.toContainText('Sugerido')
  await azul.getByRole('button', { name: 'Elegir' }).click()
  await expect(page.getByText('Se aplicó a 1 productos de pedidos abiertos.')).toBeVisible()
  await expect(fila.locator('[data-prueba="elegida"]')).toHaveText('Elegido: SERIE-TN · Azul, por admin.')
  await expect(azul.getByRole('button', { name: 'Elegido' })).toBeDisabled()
  expect((await detalle(await apiDe('admin'), id)).lineas[0]).toMatchObject({ estado: 'Emparejada', como: 'Elegido' })
})

test('el administrador trae por número un pedido pagado que figura embalado; los demás no ven el botón', async ({ page, browser }) => {
  // Pagado antes de la carga inicial y embalado en Tienda Nube: no entra solo.
  await enLaTienda({ id: 910605, numero: 605, envio: 'unshipped', horas: 48, productos: [paleta] })
  await revisar()
  await page.goto('/pedidos')
  await expect(page.locator('[data-numero="605"]')).toHaveCount(0)

  await page.locator('[data-prueba="traer"]').click()
  const dialogo = page.locator('[data-prueba="dialogo-traer"]')
  await page.locator('#t-numero').fill('605')
  await dialogo.getByRole('button', { name: 'Buscar' }).click()
  await expect(dialogo.locator('[data-prueba="vista-traer"]')).toContainText('#605 · 1 productos · en Tienda Nube embalado')
  await dialogo.getByRole('button', { name: 'Traer el pedido #605' }).click()
  await expect(page.getByText('Se trajo el pedido #605.')).toBeVisible()
  await expect(page.locator('[data-numero="605"]')).toBeVisible()

  // Uno que no existe: lo dice, sin traer nada.
  await page.locator('[data-prueba="traer"]').click()
  await page.locator('#t-numero').fill('99999')
  await dialogo.getByRole('button', { name: 'Buscar' }).click()
  await expect(dialogo).toContainText('Tienda Nube no tiene el pedido #99999.')

  const otro = await browser.newContext({ storageState: sesionDe('encargado') })
  const pagina = await otro.newPage()
  await pagina.goto('/pedidos')
  await expect(pagina.getByRole('heading', { name: 'Pedidos' })).toBeVisible()
  await expect(pagina.locator('[data-prueba="traer"]')).toHaveCount(0)
  await otro.close()
})

test('si no hay pedidos dice por qué', async ({ page }) => {
  // La lista viene vacía (la API se prueba en xUnit con cada estado): se ve el motivo.
  for (const [estado, texto] of [
    ['sinConectar', 'Tienda Nube no está conectada'],
    ['sinActivar', 'La lectura de pedidos de Tienda Nube no está activada'],
    ['conError', 'La lectura de Tienda Nube tiene un error: Tienda Nube no respondió.'],
    ['alDia', 'Tienda Nube está al día: no hay pedidos pagados pendientes.'],
  ] as const) {
    await page.route('**/api/pedidos', route => route.fulfill({ json: {
      cuantos: { PorPreparar: 0, Armando: 0, Armado: 0, Controlado: 0, Despachado: 0 }, pedidos: [],
      tiendaNube: { estado, ultimaExitosa: null, error: estado === 'conError' ? 'Tienda Nube no respondió' : null },
    } }))
    await page.goto('/pedidos')
    await expect(page.locator('[data-prueba="sin-pedidos"]')).toContainText(texto)
    await page.unrouteAll()
  }
})
