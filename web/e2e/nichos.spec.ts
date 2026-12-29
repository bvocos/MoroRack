import { expect } from '@playwright/test'
import { test } from './planoAislado'
import { sesionDe } from './entorno'
import { IDS } from './plano'
import { esGuardadoPlano } from './ayudas'

test.use({storageState:sesionDe('encargado')})
test('nichos personalizados, recarga y controles de cámara',async({page})=>{
  const errores:string[]=[]
  page.on('pageerror',e=>errores.push(e.message))
  page.on('console',m=>{if(/Shader Error|VALIDATE_STATUS|GL_INVALID/.test(m.text())) errores.push(m.text())})
  const boton=(name:string)=>page.getByRole('button',{name,exact:true})
  const abrir=async()=>{
    await page.goto('/deposito')
    await page.locator('[data-id="'+IDS.modular+'"]').click()
  }
  async function guardar(){
    const resultado=()=>page.waitForResponse(esGuardadoPlano)
    const r=resultado()
    await boton('Guardar').click()
    const estado=(await r).status()
    if(estado===409){
      const confirmado=resultado()
      await boton('Guardar igual').click()
      expect((await confirmado).status()).toBe(200)
    } else expect(estado).toBe(200)
  }
  await abrir()
  await boton('Personalizar nichos').click()
  const divisor=page.locator('#nicho-divisor')
  await divisor.fill('45,5')
  await divisor.blur()
  await expect(page.locator('#nicho-ancho')).toHaveValue('45,5')
  await boton('Unir nichos').click()
  await expect(page.locator('.individual svg rect')).toHaveCount(9)
  await boton('Deshacer').click()
  await boton('Dividir verticalmente').click()
  await expect(page.locator('.individual svg rect')).toHaveCount(11)
  await boton('Deshacer').click()
  await expect(page.locator('.individual svg rect')).toHaveCount(10)
  await boton('Rehacer').click()
  await guardar()
  await abrir()
  await expect(page.locator('.individual svg rect')).toHaveCount(11)
  await boton('3D').click()
  const transparencia=boton('Transparencia automática')
  await expect(transparencia).toHaveAttribute('aria-pressed','true')
  await transparencia.click()
  await boton('Ocultar paredes').click()
  await boton('Desde arriba').click()
  await transparencia.click()
  await expect(boton('Ver paredes')).toBeVisible()
  await boton('General').click()
  await page.getByLabel('Ver un pasillo').selectOption('1')
  await page.locator('#b3d-codigo').fill('P01-E02-N21-C01')
  await page.locator('#b3d-codigo').press('Enter')
  await expect(page.locator('.vista3d .ficha')).toContainText('Nicho')
  await expect(boton('Guardar')).toBeDisabled()
  await abrir()
  await boton('Volver a uniforme').click()
  await guardar()
  expect(errores).toEqual([])
})
