import { expect } from '@playwright/test'
import { test } from './planoAislado'
import { sesionDe } from './entorno'
import { IDS } from './plano'
import { esGuardadoPlano } from './ayudas'

test.use({storageState:sesionDe('encargado')})
test('mesa equipada y movimiento conjunto e individual con recarga',async({page})=>{
  const pieza=(id:string)=>page.locator('[data-id="'+id+'"]').first()
  const boton=(name:string)=>page.getByRole('button',{name,exact:true})
  async function guardar(){
    const respuesta=page.waitForResponse(esGuardadoPlano)
    await boton('Guardar').click()
    const r=await respuesta
    expect(r.status(),await r.text()).toBe(200)
  }
  async function mover(y:string){
    await page.locator('#e-y').fill(y)
    await page.locator('#e-y').blur()
  }
  await page.goto('/deposito')
  await pieza(IDS.mesa).click()
  await page.locator('#estante-superior').check()
  await page.locator('#superficie').selectOption('Madera')
  await page.locator('.equipo summary').click()
  await page.locator('#eq-tipo').selectOption('Lector')
  await page.locator('#eq-apoyo').selectOption('Superior')
  await page.locator('#eq-rotacion').fill('30')
  await boton('Agregar accesorio').click()
  await expect(pieza(IDS.mesa).locator('[data-equipo="Lector"]')).toHaveCount(1)
  await page.locator('.estacion summary').click()
  await page.locator('#socio').selectOption(IDS.modular)
  await boton('Agrupar').click()
  await mover('3')
  await guardar()
  await page.reload()
  await pieza(IDS.modular).click()
  await expect(page.locator('#e-y')).toHaveValue(/^3([.,]0+)?$/)
  await page.locator('.estacion summary').click()
  await page.locator('#individual').check()
  await mover('2')
  await guardar()
  await page.reload()
  await pieza(IDS.mesa).click()
  await expect(page.locator('#e-y')).toHaveValue(/^3([.,]0+)?$/)
  await expect(page.locator('#estante-superior')).toBeChecked()
  await expect(pieza(IDS.mesa).locator('[data-equipo="Lector"]')).toHaveCount(1)
  await page.locator('.estacion summary').click()
  await boton('Desagrupar').click()
  await mover('2')
  await guardar()
  await boton('3D').click()
  await expect(page.locator('.vista3d canvas').first()).toBeVisible()
})
