import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { apiDe, aviso, cambiarModo, enUbicacion, escanear, guardarPorApi, irAStock, retener, saldo } from './ayudas'
import { visible } from './nombres'
import { test as pruebaAislada } from './planoAislado'

test.use({ storageState: sesionDe('armador') })

const PELOTAS = '7790000000003'

test('carga progresiva móvil separa asignación y conteo sin duplicar lecturas',async({page})=>{
  await page.setViewportSize({width:390,height:844})
  await irAStock(page,'guardar')
  await page.getByLabel('Carga progresiva con confirmación').check()
  await escanear(page,PELOTAS)
  await escanear(page,'P01-E02-N03-C03')
  await escanear(page,PELOTAS)
  const confirmar=page.getByRole('button',{name:'Confirmar asignación'})
  await expect(confirmar).toBeEnabled()
  await page.locator('#s-cantidad').fill('2')
  await confirmar.click()
  await expect(aviso(page)).toContainText('quedan 2')
  await expect(confirmar).toBeDisabled()
  await expect(page.locator('.totales')).toContainText('sin conteos')
  await page.getByLabel('Conteo físico total').check()
  // Mientras llega el producto, la persona ya escribe lo contado: cuando llega la respuesta no le saca el foco (antes lo
  // tipeado después iba al campo de lectura y «Registrar conteo» quedaba deshabilitado).
  const producto=retener(page,u=>/\/api\/stock\/articulos\/[^/]+$/.test(u.pathname))
  const registrarConteo=page.getByRole('button',{name:'Registrar conteo'})
  await escanear(page,PELOTAS)
  await expect(page.locator('#s-cantidad')).toHaveValue('')
  await expect(registrarConteo).toBeDisabled()
  await page.locator('#s-cantidad').click()
  await page.locator('#s-cantidad').pressSequentially('1')
  producto.soltar()
  await expect(registrarConteo).toBeEnabled()
  await expect(page.locator('#s-cantidad')).toHaveValue('1')
  await expect(page.locator('#s-cantidad')).toBeFocused()
  await expect(page.locator('#s-lectura')).toHaveValue('')
  await registrarConteo.click()
  await expect(page.locator('.totales')).toContainText('Verificado físicamente: 1')
  await expect(page.locator('.consulta .lista')).toContainText('diferencia -1')
  await expect(page.locator('.consulta li').filter({hasText:'P01-E02-N03-C03'}).locator('.numero')).toHaveText('2')
  await escanear(page,PELOTAS)
  await page.locator('#s-cantidad').fill('0')
  await page.getByRole('button',{name:'Registrar conteo'}).click()
  await expect(page.locator('.consulta .lista')).toContainText('Contado 0')
  await expect(page.locator('.consulta .lista')).toContainText('diferencia -2')
})

for (const [codigo, tipo] of [['P01-E01-N01-C01', 'rack'], ['P01-E02-N01-C01', 'modular'], ['P01-E03-N01-C01', 'cajones'], ['RECEPCION', 'zona']]) {
  pruebaAislada(`guarda, retira y consulta en ${tipo} (${codigo})`, async ({ page }) => {
    await irAStock(page, 'guardar')
    await enUbicacion(page, codigo)
    // Dos lecturas seguidas, sin esperar la primera: suman las dos.
    await escanear(page, PELOTAS)
    await escanear(page, PELOTAS)
    await expect(aviso(page)).toHaveText(`Guardaste 1 × ${visible('PEL-3')}. En ${codigo} quedan 2.`)

    await cambiarModo(page, 'Retirar')
    await enUbicacion(page, codigo)
    await escanear(page, PELOTAS)
    await expect(aviso(page)).toHaveText(`Sacaste 1 × ${visible('PEL-3')}. En ${codigo} quedan 1.`)

    await cambiarModo(page, 'Consultar')
    await escanear(page, codigo)
    await expect(page.locator('.consulta h2')).toHaveText(codigo)
    await expect(page.locator('.consulta .lista li')).toHaveText([/Pelotas x3.*1$/s])
  })
}

test('cantidades con coma y «*3» desde la pistola', async ({ page }) => {
  await irAStock(page, 'guardar')
  await enUbicacion(page, 'P01-E01-N02-C01')
  await page.fill('#s-cantidad', '2,5')
  await escanear(page, '7790000009999')
  await expect(aviso(page)).toHaveText(`Guardaste 2,5 × ${visible('CESPED')}. En P01-E01-N02-C01 quedan 2,5.`)
  await expect(page.locator('#s-cantidad')).toHaveValue('1')
  await escanear(page, '*3')
  await expect(aviso(page)).toHaveText('El próximo producto va por 3.')
  await escanear(page, '7790000009999')
  await expect(aviso(page)).toHaveText(`Guardaste 3 × ${visible('CESPED')}. En P01-E01-N02-C01 quedan 5,5.`)
  await page.fill('#s-cantidad', '1,2345')
  await escanear(page, '7790000009999')
  await expect(aviso(page)).toContainText('La cantidad no es válida')
})

test('mueve a una zona y lo deshace', async ({ page }) => {
  const api = await apiDe('armador')
  await guardarPorApi(api, 'P01-E01-N02-C02', '7790000102800', 1)
  await irAStock(page, 'mover')
  await enUbicacion(page, 'P01-E01-N02-C02')
  await escanear(page, 'CUARENTENA')
  await expect(page.locator('.lugar')).toHaveText([/P01-E01-N02-C02/, /CUARENTENA/])
  await escanear(page, '7790000102800')
  await expect(aviso(page)).toHaveText(`Moviste 1 × ${visible('BP1028')}. En CUARENTENA quedan 1.`)

  const ultimo = page.locator('.recientes li').first()
  await expect(ultimo).toContainText(`movió 1 × ${visible('BP1028')} de P01-E01-N02-C02 a CUARENTENA`)
  await ultimo.getByRole('button', { name: 'Deshacer' }).click()
  await expect(aviso(page)).toHaveText(`Deshecho: movió 1 × ${visible('BP1028')} de P01-E01-N02-C02 a CUARENTENA.`)
  expect(await saldo(api, 'P01-E01-N02-C02', '7790000102800')).toBe(1)
  expect(await saldo(api, 'CUARENTENA', '7790000102800')).toBe(0)
})

test('en una mesa no se guarda nada, y lo que «no se guarda» tampoco', async ({ page }) => {
  await irAStock(page, 'guardar')
  await escanear(page, 'P01-E04')
  await expect(aviso(page)).toHaveText('P01-E04 es una mesa: no tiene ubicaciones y no se guarda nada en ella.')
  await enUbicacion(page, 'P01-E01-N03-C01')
  await escanear(page, 'ENVIO')
  await expect(aviso(page)).toHaveText(`${visible('ENVIO')} está marcado como «no se guarda en el depósito».`)
})

test('retirar más de lo que hay no se puede', async ({ page }) => {
  await irAStock(page, 'retirar')
  await enUbicacion(page, 'P01-E01-N03-C02')
  await escanear(page, PELOTAS)
  await expect(aviso(page)).toContainText('no alcanza para sacar 1')
})
