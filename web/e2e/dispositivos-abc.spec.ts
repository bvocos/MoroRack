import {expect,test} from '@playwright/test'
import {apiDe,guardarPorApi,idArticulo,idUbicacion,irAStock,lectura,saldo} from './ayudas'
import {sesionDe} from './entorno'

test.use({storageState:sesionDe('admin')})
test('ABC calcula, filtra, audita una excepción y respeta el saldo',async({page},info)=>{
  const api=await apiDe('admin')
  const barras=info.project.name==='celular'?'7790000120202':'7790000120201'
  const lugar='P01-E01-N01-C01'
  const sku=(await lectura(api,barras)).articulos[0].codigo
  await guardarPorApi(api,lugar,barras,3)
  const articuloId=await idArticulo(api,barras)
  const desdeId=await idUbicacion(api,lugar)
  expect((await api.post('/api/stock/movimientos',{data:{articuloId,desdeId,cantidad:2}})).ok()).toBe(true)
  const previo=await saldo(api,lugar,barras)
  await irAStock(page,'guardar')
  const boton=(name:string)=>page.getByRole('button',{name,exact:true})
  await boton('Clasificación ABC').click()
  const panel=page.locator('fieldset.abc')
  await panel.getByText('Configurar y recalcular').click()
  await panel.getByLabel('Umbral A (%)').fill('98')
  await expect(boton('Guardar y recalcular')).toBeDisabled()
  await panel.getByLabel('Umbral A (%)').fill('80')
  await panel.getByLabel('Salidas mínimas').fill('1')
  await boton('Guardar y recalcular').click()
  await expect(panel.locator('b').first()).toContainText('Calculado el')
  await panel.getByPlaceholder('SKU o producto').fill(sku)
  await boton('Filtrar').click()
  const fila=panel.locator('article').filter({hasText:'2 unidades'}).first()
  await expect(fila).toContainText('1 salida')
  await fila.getByRole('button',{name:'Excepción',exact:true}).click()
  await panel.getByLabel('Clase manual').selectOption('C')
  await expect(boton('Aplicar excepción')).toBeDisabled()
  await panel.getByPlaceholder('Motivo de la excepción').fill('Verificación '+info.project.name)
  await boton('Aplicar excepción').click()
  await expect(fila).toContainText('Verificación '+info.project.name)
  await expect(fila.locator('strong')).toHaveText('C')
  expect(await panel.evaluate(e=>e.scrollWidth<=e.clientWidth+1)).toBe(true)
  expect(await saldo(api,lugar,barras)).toBe(previo)
  await api.dispose()
})
