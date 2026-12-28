import { expect, test, type Page } from '@playwright/test'
import { sesionDe } from './entorno'
import { apiDe, aviso, cambiarModo, enUbicacion, escanear, guardarPorApi, idArticulo, irAStock, saldo } from './ayudas'
import { visible } from './nombres'

test.use({ storageState: sesionDe('armador') })

/**
 * El local hecho fácil, en las tres pantallas. Cada pantalla tiene sus productos LOC{n}-* del Dux falso, que no usa ninguna
 * otra prueba, y guarda en la zona PISO-LOCAL, que es sólo de estas pruebas.
 */
const PANTALLA: Record<string, number> = { computadora: 1, tablet: 2, celular: 3 }
const ZONA = 'PISO-LOCAL'
const barras = (n: number, k: 'A' | 'B' | 'P' | 'Q' | 'F') => `77900001500${n}${'ABPQF'.indexOf(k) + 1}`

const sinDesborde = async (page: Page) =>
  expect(await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)).toBeLessThanOrEqual(0)

const enLocal = async (n: number, k: 'A' | 'B' | 'P' | 'Q' | 'F') => {
  const api = await apiDe('encargado')
  const r = await (await api.get(`/api/stock/articulos/${await idArticulo(api, barras(n, k))}`)).json()
  return r.articulo.enLocal as boolean
}

test('Guardar en el LOCAL de corrido con Deshacer, pasar al local con un corte de wifi, volver al depósito y la sección Local', async ({ page }, info) => {
  const n = PANTALLA[info.project.name] ?? 1
  const api = await apiDe('encargado')

  // a. El LOCAL como destino: se elige una vez y se escanean varios seguidos, sin ubicación ni cantidad.
  await irAStock(page, 'guardar')
  const local = page.locator('[data-prueba="destino-local"]')
  await local.click()
  await expect(local).toHaveAttribute('aria-pressed', 'true')
  await expect(page.locator('[data-prueba="destino"]')).toContainText('LOCAL')
  await expect(page.locator('#s-cantidad')).toHaveCount(0)
  await expect(page.locator('#s-lectura')).toBeFocused()
  await escanear(page, barras(n, 'A'))
  await escanear(page, barras(n, 'B'))
  const guardados = page.locator('[data-prueba="guardados-local"] li')
  await expect(guardados).toHaveCount(2)
  await expect(aviso(page)).toContainText('quedó en el local')
  expect(await enLocal(n, 'A')).toBe(true)
  expect(await enLocal(n, 'B')).toBe(true)
  await sinDesborde(page)
  await info.attach('guardar-en-el-local', { body: await page.screenshot({ fullPage: true }), contentType: 'image/png' })

  // Deshacer el último: se le quita la marca y el campo sigue listo para la pistola.
  await page.locator(`[data-prueba="guardados-local"] li[data-codigo="LOC${n}-B"]`).getByRole('button', { name: 'Deshacer' }).click()
  await expect(aviso(page)).toContainText('ya no está marcado en el local')
  await expect(page.locator(`[data-prueba="guardados-local"] li[data-codigo="LOC${n}-B"]`)).toContainText('deshecho')
  expect(await enLocal(n, 'B')).toBe(false)
  await expect(page.locator('#s-lectura')).toBeFocused()

  // Un corte de wifi al guardar en el LOCAL: la marca se registra pero la respuesta se pierde. Volver a escanear el producto
  // reintenta con el mismo identificador: no figura «ya estaba en el local» y se puede deshacer.
  let sinRed = true
  await page.route('**/api/stock/local/marcar', async (ruta) => {
    if (!sinRed) return ruta.fallback()
    await ruta.fetch()
    await ruta.abort('internetdisconnected')
  })
  await escanear(page, barras(n, 'B'))
  await expect(aviso(page)).toContainText('No hay conexión', { timeout: 20_000 })
  expect(await enLocal(n, 'B')).toBe(true)
  sinRed = false
  await escanear(page, barras(n, 'B'))
  await expect(aviso(page)).toContainText(`${visible(`LOC${n}-B`)}: quedó en el local.`)
  const otraVez = page.locator(`[data-prueba="guardados-local"] li[data-codigo="LOC${n}-B"]`).first()
  await expect(otraVez).toContainText('en el local')
  await expect(otraVez).not.toContainText('ya estaba')
  await otraVez.getByRole('button', { name: 'Deshacer' }).click()
  await expect(aviso(page)).toContainText('ya no está marcado en el local')
  expect(await enLocal(n, 'B')).toBe(false)

  // Escanear una ubicación vuelve a guardar en el depósito.
  await enUbicacion(page, ZONA)
  await expect(local).toHaveAttribute('aria-pressed', 'false')
  await expect(page.locator('#s-cantidad')).toBeVisible()

  // b. «Pasar al local» desde una ubicación, con cantidad, y un corte de wifi: la respuesta se pierde, se reintenta y no se retira dos veces.
  await guardarPorApi(api, ZONA, barras(n, 'P'), 4)
  await cambiarModo(page, 'Consultar')
  await escanear(page, barras(n, 'P'))
  const fila = page.locator('.consulta .lista li').filter({ hasText: ZONA })
  await fila.locator('[data-prueba="pasar-local"]').click()
  const dialogo = page.getByRole('dialog', { name: 'Pasar al local' })
  await dialogo.locator('#pase-cantidad').fill('1')
  let cortado = true
  await page.route('**/api/stock/local/pasar', async (ruta) => {
    if (!cortado) return ruta.fallback()
    await ruta.fetch() // La API lo registra…
    await ruta.abort('internetdisconnected') // …pero la respuesta no llega.
  })
  await dialogo.locator('[data-prueba="confirmar-pase"]').click()
  await expect(dialogo.getByRole('alert')).toContainText('Se cortó la conexión', { timeout: 20_000 })
  await expect(dialogo.locator('#pase-cantidad')).toBeDisabled()
  await info.attach('pase-sin-conexion', { body: await page.screenshot(), contentType: 'image/png' })
  cortado = false
  await dialogo.getByRole('button', { name: 'Reintentar' }).click()
  await expect(dialogo).toHaveCount(0)
  await expect(aviso(page)).toContainText(`Pasaste 1 × ${visible(`LOC${n}-P`)} de ${ZONA} al local. En ${ZONA} quedan 3.`)
  expect(await saldo(api, ZONA, barras(n, 'P'))).toBe(3)
  expect(await enLocal(n, 'P')).toBe(true)
  await expect(page.locator('[data-prueba="local"]')).toContainText('Local: 7 (según Dux)')

  // Lo contrario es guardar en el depósito: si ya no queda ninguno en el local, se ofrece quitar la marca.
  expect((await api.put('/api/stock/articulos/local', { data: { ids: [await idArticulo(api, barras(n, 'Q'))], enLocal: true } })).ok()).toBe(true)
  await cambiarModo(page, 'Guardar')
  await enUbicacion(page, ZONA)
  await page.locator('#s-cantidad').fill('2')
  await page.locator('#s-lectura').focus()
  await escanear(page, barras(n, 'Q'))
  const ofrecer = page.locator('[data-prueba="ofrecer-quitar-marca"]')
  await expect(ofrecer).toContainText('ya no queda ninguno ahí')
  await ofrecer.getByRole('button', { name: 'Quitar la marca' }).click()
  await expect(aviso(page)).toContainText('ya no está marcado en el local')
  expect(await enLocal(n, 'Q')).toBe(false)

  // d. En «Falta ubicar», los que tienen hasta N unidades, elegidos de a varios y mandados al local.
  const carga = page.locator('[data-prueba="carga"]')
  await carga.locator('#c-filtro').fill(`poquito ${info.project.name}`)
  await carga.locator('[data-prueba="hasta"]').fill('1')
  await expect(carga.locator('[data-prueba="fila"]')).toHaveCount(1)
  await expect(carga.locator('[data-prueba="fila"]')).toHaveAttribute('data-codigo', `LOC${n}-F`)
  await carga.locator('[data-prueba="elegir-pagina"]').click()
  await carga.locator('[data-prueba="revisar-elegidos"]').click()
  await carga.locator('[data-prueba="confirmar-local"]').click()
  await expect(carga.getByRole('status')).toContainText('Quedó marcado 1 producto como Local')
  expect(await enLocal(n, 'F')).toBe(true)
  await sinDesborde(page)

  // c. La sección «Local»: cantidad según Dux, si también hay en el depósito y dónde, y desde cuándo; con búsqueda y filtros.
  if (n === 1) await page.getByRole('link', { name: 'Local', exact: true }).click()
  else await page.goto('/local')
  await expect(page.locator('h1')).toHaveText('Local')
  await page.locator('[data-prueba="buscar-local"]').fill(`LOC${n}`)
  const filas = page.locator('[data-prueba="fila-local"]')
  await expect(filas).toHaveCount(3)
  const pase = filas.and(page.locator(`[data-codigo="LOC${n}-P"]`))
  await expect(pase.locator('[data-prueba="cantidad-local"]')).toHaveText('Local: 7 (según Dux)')
  await expect(pase.locator('[data-prueba="en-deposito"]')).toContainText(`También en el depósito: 3`)
  await expect(pase.locator('[data-prueba="en-deposito"]')).toContainText(`${ZONA} (3)`)
  await expect(pase).toContainText(`En el local desde ${new Date().toLocaleDateString('es-AR', { day: 'numeric', month: 'numeric', year: '2-digit' })}`)
  await page.locator('[data-prueba="deposito-local"]').getByText('Sólo en el local').click()
  await expect(filas).toHaveCount(2)
  await expect(filas.and(page.locator(`[data-codigo="LOC${n}-P"]`))).toHaveCount(0)
  await sinDesborde(page)
  await info.attach('seccion-local', { body: await page.screenshot({ fullPage: true }), contentType: 'image/png' })
})
