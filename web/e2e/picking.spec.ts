import { expect,test } from '@playwright/test'
import { sesionDe } from './entorno'
import { apiDe, guardarPorApi, saldo } from './ayudas'
import { llega,BARRAS,leerEnPedido } from './pedidos'

test.use({storageState:sesionDe('armador')})
test('lote móvil reparte las extracciones y permite informar un faltante',async({page})=>{
  await page.setViewportSize({width:390,height:844})
  const api=await apiDe('armador')
  const lugar='P01-E02-N02-C03'
  await guardarPorApi(api,lugar,BARRAS.bp1028,3)
  for(const numero of [701,702])
    await llega({id:920000+numero,numero,productos:[{sku:'BP1028',nombre:'Paleta Bullpadel talle 2',cantidad:2}]})
  await page.goto('/pedidos')
  for(const numero of [701,702]) await page.getByLabel('Seleccionar pedido '+numero).check()
  await page.getByRole('button',{name:'Preparar (2)',exact:true}).click()
  await expect(page.locator('.paradas')).toContainText(lugar)
  await page.getByRole('button',{name:'Retiro manual'}).click()
  const dialogo=page.getByRole('dialog')
  await dialogo.locator('select').selectOption({index:1})
  await dialogo.getByLabel('Cantidad a retirar').fill('1')
  await dialogo.getByRole('button',{name:'Confirmar retiro'}).click()
  await expect(page.locator('.producto').first()).toContainText('Por extraer 1')
  expect(await saldo(api,lugar,BARRAS.bp1028)).toBe(2)
  await page.getByRole('button',{name:'Informar faltante'}).click()
  await dialogo.locator('textarea').fill('Verificar la gaveta')
  await dialogo.getByRole('button',{name:'Registrar sin descontar stock'}).click()
  await expect(page.locator('.producto').first()).toContainText('Verificar la gaveta')
  const otro=(await page.locator('h1').innerText()).includes('701')?702:701
  await page.locator('.estados button').filter({hasText:'#'+otro}).click()
  await expect(page.locator('h1')).toContainText('#'+otro)
  await leerEnPedido(page,lugar)
  await leerEnPedido(page,BARRAS.bp1028)
  await expect(page.locator('.producto').first()).toContainText('Por extraer 1')
  expect(await saldo(api,lugar,BARRAS.bp1028)).toBe(1)
})
