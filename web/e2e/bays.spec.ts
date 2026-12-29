import { expect } from '@playwright/test'
import { test } from './planoAislado'
import { sesionDe } from './entorno'
import { IDS } from './plano'
import { esGuardadoPlano } from './ayudas'

test.use({ storageState: sesionDe('encargado') })
test('tramos, historial, vista frontal y recarga',async ({page})=>{
  async function abrir(){
    await page.goto('/deposito')
    await page.locator('[data-id="'+IDS.pantallas+'"]').click()
  }
  async function guardar(){
    const respuesta=page.waitForResponse(esGuardadoPlano)
    await page.getByRole('button',{name:'Guardar',exact:true}).click()
    const status=(await respuesta).status()
    if(status===409){
      const confirmado=page.waitForResponse(esGuardadoPlano)
      await page.getByRole('button',{name:'Guardar igual'}).click()
      expect((await confirmado).status()).toBe(200)
    } else expect(status).toBe(200)
  }
  async function editar(id:string,v:string){
    await page.locator('#'+id).fill(v)
    await page.locator('#'+id).blur()
  }
  await abrir()
  await page.getByText('Personalizar por tramo',{exact:true}).click()
  await editar('cantidad-tramos','3')
  await page.locator('#tramo-activo').selectOption('1')
  await editar('largo-tramo','0,7')
  await editar('niveles-tramo','2')
  await editar('divisiones-tramo','3')
  await editar('individual-altura-util','35')
  await page.getByRole('button',{name:'Deshacer',exact:true}).click()
  await expect(page.locator('#individual-altura-util')).toHaveValue('')
  await page.getByRole('button',{name:'Rehacer',exact:true}).click()
  await guardar()
  await abrir()
  await page.locator('#tramo-activo').selectOption('1')
  await expect(page.locator('#individual-altura-util')).toHaveValue('35')
  await expect(page.locator('#divisiones-tramo')).toHaveValue('3')
  await expect(page.locator('.individual svg rect.interactivo')).toHaveCount(12)
  await page.getByText('Volver a uniforme',{exact:true}).click()
  await guardar()
})
