import {expect,test} from '@playwright/test'
import {sesionDe} from './entorno'
import {irAStock} from './ayudas'

test.use({storageState:sesionDe('armador'), viewport:{width:390,height:844},hasTouch:true,isMobile:true})
test('recepción por escaneo, pausa y traslado a ubicación sugerida',async({page})=>{
  await irAStock(page,'guardar')
  const boton=(name:string)=>page.getByRole('button',{name,exact:true})
  await boton('Recepciones').click()
  await page.getByLabel('Referencia manual').fill('E2E-REC-01')
  await boton('Crear recepción').click()
  const operacion=page.getByLabel('Operación',{exact:true})
  const lector=page.getByLabel('Código',{exact:true})
  async function escanear(accion:string){
    await operacion.selectOption(accion)
    await lector.fill('7790000120201')
    await lector.press('Enter')
    await expect(page.getByLabel('Cantidad',{exact:true})).toBeVisible()
  }
  await escanear('esperar')
  await boton('Cargar cantidad esperada').click()
  await expect(page.locator('article')).toContainText('Esperadas 1')
  await escanear('recibir')
  await boton('Recibir').click()
  await expect(page.locator('article')).toContainText('Recibidas 1')
  await boton('Pausar').click()
  await boton('Continuar').click()
  await escanear('controlar')
  await boton('Controlar en buen estado').click()
  await expect(page.locator('article')).toContainText('Controladas 1')
  await escanear('guardar')
  await page.getByRole('button',{name:/Recomendada/}).click()
  await boton('Almacenar').click()
  await expect(page.locator('article')).toContainText('Almacenadas 1')
  await page.getByText('Finalizar recepción').click()
  await boton('Confirmar cierre').click()
  await expect(page.locator('.recepcion > strong')).toContainText('Cerrada')
  expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1)).toBe(true)
})
