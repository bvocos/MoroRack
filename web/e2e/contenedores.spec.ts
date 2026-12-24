import { expect,test } from '@playwright/test'
import { sesionDe } from './entorno'
import { IDS } from './plano'
import { guardarPorApi,idUbicacion,saldo } from './ayudas'

test.use({storageState:sesionDe('encargado')})
test('contenedor removible con saldo, traslado, búsqueda 3D, etiqueta y retiro',async({page})=>{
  const api=page.request
  const codigo='CT-E2E-01'
  const barras='7790000000003'
  const boton=(name:string)=>page.getByRole('button',{name,exact:true})
  async function abrir(){
    await page.goto('/deposito')
    await page.locator('[data-id="'+IDS.modular+'"]').click()
    await page.locator('.moviles summary').click()
  }
  async function guardar(){
    const respuesta=page.waitForResponse(r=>r.url().endsWith('/api/deposito')&&r.request().method()==='PUT')
    await boton('Guardar').click()
    const r=await respuesta
    expect(r.status(),await r.text()).toBe(200)
  }
  await abrir()
  await page.locator('#ct-codigo').fill(codigo)
  for(const k of ['ancho','alto','fondo']) {
    await page.locator('#ct-'+k).fill('20')
    await page.locator('#ct-'+k).blur()
  }
  await boton('Agregar contenedor').click()
  await expect(page.locator('#ct-elegir')).toContainText('Vacío')
  await guardar()
  await boton('Quitar').click()
  await expect(page.locator('.panel h2').first()).toContainText('P01-E02')
  await expect(boton('Guardar')).toBeDisabled()
  const id=await idUbicacion(api,codigo)
  await guardarPorApi(api,codigo,barras,3)
  await abrir()
  await page.locator('#ct-elegir').selectOption(id)
  await expect(page.locator('#ct-elegir')).toContainText('Con stock')
  await page.locator('#ct-destino').selectOption({label:'P01-E03-N01-C02'})
  await boton('Aplicar cambios').click()
  await guardar()
  expect(await saldo(api,codigo,barras)).toBe(3)
  await boton('3D').click()
  await page.locator('#b3d-codigo').fill(codigo)
  await page.locator('#b3d-codigo').press('Enter')
  await expect(page.locator('.vista3d .ficha')).toContainText('P01-E03-N01-C02')
  await page.goto('/deposito/etiquetas')
  await page.locator('#et-alcance').selectOption('contenedores')
  await expect(page.locator('#et-contenedor')).toContainText(codigo)
  await abrir()
  await page.locator('#ct-elegir').selectOption(id)
  await boton('Retirar').click()
  await guardar()
  expect(await idUbicacion(api,codigo)).toBe(id)
  expect(await saldo(api,codigo,barras)).toBe(3)
  const r=await api.post('/api/stock/movimientos',{data:{articuloId:(await (await api.get('/api/stock/lectura?codigo='+barras)).json()).articulos[0].id,cantidad:3,desdeId:id}})
  expect(r.ok()).toBe(true)
})
