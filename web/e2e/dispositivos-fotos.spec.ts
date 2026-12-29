import { expect, test, type Browser, type Page } from '@playwright/test'
import { sesionDe, type Perfil } from './entorno'
import { apiDe, aviso, escanear, guardarPorApi, irAStock, retener } from './ayudas'
import { abrirPedido, armarPorApi, avisoPedido, leerEnPedido, llega } from './pedidos'
import { URL_TN, type ProductoTn } from './tiendaNubeFalsa'

/**
 * La foto del producto, de Tienda Nube, al armar, al embalar y en Stock, en las tres pantallas. Cada pantalla tiene sus
 * productos (FOTO{n} con talles S y M, FOTO{n}-SIN y FOTO{n}-DUDA del Dux falso) y sus pedidos (841 a 843 y 851 a 853).
 * Guarda en PALLET-1.
 */
const PANTALLA: Record<string, number> = { computadora: 1, tablet: 2, celular: 3 }
const LUGAR = 'PALLET-1'

async function como(browser: Browser, perfil: Perfil) {
  const contexto = await browser.newContext({ storageState: sesionDe(perfil) })
  return { contexto, page: await contexto.newPage() }
}

const img = (nombre: string) => `${URL_TN}/__img/${nombre}.svg`
const foto = (page: Page, linea: string) => page.locator(`li[data-sku="${linea}"] [data-prueba="foto"]`)

test('la foto del producto al armar, al embalar y en Stock: la de la variante, sin foto un ícono y nada si el emparejado es dudoso', async ({ browser }, info) => {
  const n = PANTALLA[info.project.name] ?? 1
  const barras = { s: `77900001700${n}1`, m: `77900001700${n}2`, sin: `77900001700${n}3`, duda: `77900001700${n}4` }
  const encargado = await apiDe('encargado')
  for (const b of Object.values(barras)) await guardarPorApi(encargado, LUGAR, b, 2)
  const producto = 976000 + n * 10
  const remera = (talle: string): ProductoTn => ({ sku: `FOTO${n}`, nombre: `Remera con Foto ${n} (${talle})`, cantidad: 1, valores: [talle],
    producto, variante: producto * 10 + (talle === 'S' ? 1 : 2), foto: `remera-${n}`, fotoVariante: talle === 'S' ? `remera-${n}-s` : undefined })
  const id = await llega({ id: 910840 + n, numero: 840 + n, productos: [
    remera('S'), remera('M'),
    { sku: `FOTO${n}-SIN`, nombre: `Gorra sin Foto ${n}`, cantidad: 1 },
    { sku: `FOTO${n}-DUDA`, nombre: `Muñequera Dudosa ${n}`, cantidad: 1, foto: `dudosa-${n}-a` },
  ] })
  // Otro producto de Tienda Nube, con otra foto, que también es FOTO{n}-DUDA: en Stock, su foto es dudosa.
  await llega({ id: 910850 + n, numero: 850 + n, productos: [{ sku: `FOTO${n}-DUDA`, nombre: `Muñequera Dudosa Otra ${n}`, cantidad: 1, foto: `dudosa-${n}-b` }] })

  // Al armar: la de la variante (S), la del producto si la variante no tiene (M), y un ícono si no hay.
  const armador = await como(browser, 'armador')
  await abrirPedido(armador.page, id)
  const lineas = armador.page.locator('li[data-sku]')
  await expect(lineas.filter({ hasText: '(S)' }).locator('[data-prueba="foto"]')).toHaveAttribute('data-url', img(`remera-${n}-s`))
  await expect(lineas.filter({ hasText: '(M)' }).locator('[data-prueba="foto"]')).toHaveAttribute('data-url', img(`remera-${n}`))
  await expect(foto(armador.page, `FOTO${n}-DUDA`)).toHaveAttribute('data-url', img(`dudosa-${n}-a`))
  await expect(foto(armador.page, `FOTO${n}-SIN`)).toBeDisabled()
  await expect(foto(armador.page, `FOTO${n}-SIN`).locator('.pi-image')).toBeVisible()
  await expect(lineas.filter({ hasText: '(S)' }).locator('[data-prueba="foto"] img')).toHaveJSProperty('complete', true)

  // Se agranda al tocarla, y se cierra.
  await lineas.filter({ hasText: '(S)' }).locator('[data-prueba="foto"]').click()
  const grande = armador.page.locator('[data-prueba="foto-grande"]')
  await expect(grande).toBeVisible()
  await expect(grande.locator('img')).toHaveAttribute('src', img(`remera-${n}-s`))
  await info.attach('foto-grande', { body: await armador.page.screenshot(), contentType: 'image/png' })
  await armador.page.keyboard.press('Escape')
  await expect(grande).toBeHidden()

  // Tomar el pedido: la foto no le saca el foco a la pistola.
  await armador.page.getByRole('button', { name: 'Armar este pedido' }).click()
  await expect(armador.page.locator('#p-lectura')).toBeFocused()
  await foto(armador.page, `FOTO${n}-DUDA`).dispatchEvent('mousedown')
  await expect(armador.page.locator('#p-lectura')).toBeFocused()
  await info.attach('al-armar', { body: await armador.page.screenshot({ fullPage: true }), contentType: 'image/png' })
  await armador.contexto.close()

  // Al embalar.
  await armarPorApi('armador', id, [[LUGAR, barras.s, 1], [LUGAR, barras.m, 1], [LUGAR, barras.sin, 1], [LUGAR, barras.duda, 1]])
  const embalador = await como(browser, 'embalador')
  await abrirPedido(embalador.page, id)
  await leerEnPedido(embalador.page, barras.s)
  const contenido = embalador.page.locator('.contenido')
  await expect(contenido).toContainText('En este bulto 1')
  await expect(contenido.locator('.linea-control').filter({ hasText: '(S)' }).locator('[data-prueba="foto"]')).toHaveAttribute('data-url', img(`remera-${n}-s`))
  await expect(contenido.locator('.linea-control').filter({ hasText: `Gorra sin Foto ${n}` }).locator('[data-prueba="foto"]')).toBeDisabled()
  await expect(avisoPedido(embalador.page)).toBeVisible()
  await info.attach('al-embalar', { body: await embalador.page.screenshot({ fullPage: true }), contentType: 'image/png' })
  await embalador.contexto.close()

  // En Stock, por el artículo emparejado.
  const stock = await como(browser, 'encargado')
  const page = stock.page
  await irAStock(page, 'consultar')
  await escanear(page, barras.s)
  await expect(page.locator('.consulta h2')).toHaveText(`Remera con Foto ${n}`)
  await expect(page.locator('.consulta [data-prueba="foto"]')).toHaveAttribute('data-url', img(`remera-${n}-s`))
  await escanear(page, barras.duda)
  await expect(page.locator('.consulta h2')).toHaveText(`Muñequera Dudosa ${n}`)
  await expect(page.locator('.consulta [data-prueba="foto"]')).toBeDisabled()
  await expect(page.locator('.consulta [data-prueba="foto"]')).not.toHaveAttribute('data-url', /.+/)

  // Al guardar: la foto llega después y no demora a la pistola.
  await irAStock(page, 'guardar')
  await escanear(page, LUGAR)
  await expect(aviso(page)).toContainText(LUGAR)
  const lenta = retener(page, u => u.pathname.includes('/api/fotos/articulo/'))
  await escanear(page, barras.m)
  await expect(aviso(page)).toContainText(`Guardaste 1 × Remera con Foto ${n} M`)
  const alLado = page.locator('.con-foto [data-prueba="foto"]')
  await expect(alLado).toBeDisabled()
  await expect(page.locator('#s-lectura')).toBeFocused()
  lenta.soltar()
  await expect(alLado).toHaveAttribute('data-url', img(`remera-${n}`))
  await alLado.click()
  await expect(page.locator('[data-prueba="foto-grande"]')).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(page.locator('#s-lectura')).toBeFocused()
  await info.attach('al-guardar', { body: await page.screenshot({ fullPage: true }), contentType: 'image/png' })

  // Al retirar, la del producto sin foto: el ícono.
  await irAStock(page, 'retirar')
  await escanear(page, LUGAR)
  await escanear(page, barras.sin)
  await expect(aviso(page)).toContainText(`Sacaste 1 × Gorra sin Foto ${n}`)
  await expect(alLado).toBeDisabled()
  await expect(alLado.locator('.pi-image')).toBeVisible()
  await stock.contexto.close()
})
