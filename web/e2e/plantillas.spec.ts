import { expect } from '@playwright/test'
import { test } from './planoAislado'
import {sesionDe} from './entorno'
import {IDS} from './plano'
import {esGuardadoPlano} from './ayudas'

test.use({storageState:sesionDe('encargado')})
test('plantillas independientes del plano, edición, copia, inserción y baja',async({page})=>{
  const boton=(name:string)=>page.getByRole('button',{name,exact:true})
  const catalogo=page.locator('.plantillas')
  async function menu(name:string) {
    await boton('Mobiliario').click()
    await page.getByRole('menuitem',{name,exact:true}).click()
  }
  await page.goto('/deposito')
  await page.locator('[data-id="'+IDS.mesa+'"]').click()
  await menu('Guardar como plantilla')
  await catalogo.getByLabel('Nombre').fill('Mesa norte')
  await catalogo.getByLabel('Categoría').fill('Despacho')
  await catalogo.getByLabel('Descripción').fill('Embalaje')
  await boton('Guardar plantilla').click()
  await catalogo.getByText('Duplicar',{exact:true}).click()
  await boton('Guardar plantilla').click()
  await expect(catalogo.locator('article')).toHaveCount(2)
  await page.reload()
  await menu('Mis plantillas')
  await catalogo.locator('article').first().getByText('Editar',{exact:true}).click()
  await catalogo.getByLabel('Nombre').fill('Mesa nueva')
  await boton('Guardar plantilla').click()
  const nueva=catalogo.locator('article').filter({hasText:'Mesa nueva'})
  await nueva.getByText('Insertar',{exact:true}).click()
  await expect(catalogo).toBeHidden()
  const codigo=await page.locator('.panel h2').first().innerText()
  expect(codigo).not.toContain('P01-E04')
  await menu('Mis plantillas')
  page.once('dialog',d=>d.accept())
  await nueva.getByText('Eliminar',{exact:true}).click()
  await expect(catalogo.locator('article')).toHaveCount(1)
  await page.keyboard.press('Escape')
  const respuesta=page.waitForResponse(esGuardadoPlano)
  await boton('Guardar').click()
  expect((await respuesta).ok()).toBeTruthy()
  await page.reload()
  await expect(page.locator('svg.plano [data-tipo="Mesa"]')).toHaveCount(2)
})
