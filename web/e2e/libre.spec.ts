import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { IDS } from './plano'

test.use({ storageState: sesionDe('encargado') })
test('mueve y gira en el borrador sin guardar invasiones', async ({page}) => {
  await page.goto('/deposito')
  const rack = page.locator('[data-id="'+IDS.rack+'"]')
  await rack.click()
  const guardar = page.getByRole('button',{name:'Guardar',exact:true})
  const libre = page.getByLabel('Movimiento libre')
  await expect(libre).toBeChecked()
  const x = page.locator('#e-x')
  async function ubicar(valor:string) {
    await x.fill(valor)
    await x.blur()
  }
  await ubicar('4')
  await expect(x).toHaveValue('4')
  await expect(guardar).toBeDisabled()
  await page.getByRole('button',{name:'Girar a la derecha',exact:true}).click()
  await expect(page.locator('#e-giro')).toHaveValue('90')
  await expect(guardar).toBeDisabled()
  await ubicar('0,4')
  await page.getByRole('button',{name:'Girar a la izquierda',exact:true}).click()
  await expect(page.locator('#e-giro')).toHaveValue('0')
  await expect(guardar).toBeDisabled()
  await ubicar('1,6')
  await expect(guardar).toBeEnabled()
  const desde = (await rack.boundingBox())!
  const hasta = (await page.locator('[data-id="'+IDS.modular+'"]').boundingBox())!
  await page.mouse.move(desde.x+desde.width/2,desde.y+desde.height/2)
  await page.mouse.down()
  await page.mouse.move(hasta.x+hasta.width/2,hasta.y+hasta.height/2,{steps:8})
  await page.mouse.up()
  await expect(guardar).toBeDisabled()
  await page.getByRole('button',{name:'Deshacer',exact:true}).click()
  await expect(guardar).toBeEnabled()
  await libre.uncheck()
  await ubicar('4')
  await expect(x).not.toHaveValue('4')
})
