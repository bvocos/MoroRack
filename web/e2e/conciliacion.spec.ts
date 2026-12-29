import { expect,test } from '@playwright/test'
import { sesionDe } from './entorno'
import { readFile } from 'node:fs/promises'

test.use({storageState:sesionDe('encargado')})

test('exporta diferencias y audita el reconteo sin ocultar la diferencia',async({page})=>{
  await page.goto('/stock/comparacion')
  const fila=page.locator('tr[data-codigo]').first()
  await expect(fila).toBeVisible()
  // El CSV no lleva el código de Dux: se reconoce por el nombre.
  const codigo=await fila.getAttribute('data-codigo')
  const nombre=(await fila.locator('td a').first().innerText()).trim()
  const descarga=page.waitForEvent('download')
  await page.getByRole('button',{name:'Exportar diferencias'}).click()
  const csv=await readFile(await (await descarga).path(),'utf8')
  expect(csv).toContain(nombre)
  expect(csv).toContain('Faltante físico')
  await fila.getByRole('button',{name:'Recontar'}).click()
  const dialogo=page.getByRole('dialog')
  await dialogo.locator('textarea').fill('Revisar la ubicación')
  await dialogo.getByRole('button',{name:'Solicitar reconteo'}).click()
  await expect(fila).toContainText('Revisar la ubicación')
  await page.reload()
  await fila.getByRole('button',{name:'Resolver'}).click()
  await dialogo.locator('textarea').fill('Se documentó la diferencia')
  await dialogo.getByRole('button',{name:'Registrar resolución'}).click()
  await expect(fila).toContainText('Se documentó la diferencia')
  await expect(fila).toHaveAttribute('data-codigo',codigo!)
})
