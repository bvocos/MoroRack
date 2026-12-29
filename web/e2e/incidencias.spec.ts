import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { IDS } from './plano'
import { esPlano } from './ayudas'

test.use({ storageState: sesionDe('encargado') })

test('selecciona en el plano el mueble sin sector desde el informe', async ({page})=>{
  await page.route(esPlano,async route=>{
    const response=await route.fetch()
    const json=await response.json()
    for(const e of json.estanterias) if(e.id===IDS.rack) e.sectorId=null
    await route.fulfill({response,json})
  })
  await page.goto('/deposito')
  await page.getByRole('button',{name:'Validar plano'}).click()
  const dialogo=page.getByRole('dialog')
  await expect(dialogo.getByText(/errores críticos/)).toBeVisible()
  await dialogo.getByText(/sin sector asignado/).first().getByRole('button').click()
  await expect(dialogo).toHaveCount(0)
  await expect(page.locator('[data-id="'+IDS.rack+'"]')).toHaveClass(/elegida/)
})
