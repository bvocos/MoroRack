import { expect,test } from '@playwright/test'
import { sesionDe } from './entorno'

test.use({storageState:sesionDe('encargado')})

for(const a4 of [false,true]) test('selección y copias en '+(a4?'A4':'rollo'),async({page})=>{
  await page.addInitScript(()=>{window.print=()=>{}})
  await page.goto('/deposito/etiquetas')
  await page.getByText('Elegir ubicaciones',{exact:false}).click()
  await page.getByRole('button',{name:'Ninguna'}).click()
  const opciones=page.locator('details input[type=checkbox]')
  await opciones.nth(0).check()
  await expect(page.locator('.muestras .codigo')).toHaveCount(1)
  await opciones.nth(1).check()
  if(a4) await page.getByLabel('Hoja A4 con varias').check()
  await page.getByLabel('Orientación').selectOption({label:'90°'})
  await page.getByLabel('Copias por código').fill('2')
  const [a,b]=await page.locator('.muestras .codigo').allTextContents()
  await page.getByRole('button',{name:'Imprimir 4',exact:true}).click()
  await expect(page.getByRole('dialog')).toBeVisible()
  await expect(page.locator('.impresion-etiquetas .pagina')).toHaveCount(a4?1:4)
  await expect(page.locator('.impresion-etiquetas .codigo')).toHaveText([a!,a!,b!,b!])
  await expect(page.getByRole('dialog').getByRole('checkbox')).toHaveCount(2)
})
