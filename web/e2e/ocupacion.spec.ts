import { expect } from '@playwright/test'
import { test } from './planoAislado'
import {sesionDe} from './entorno'
import {guardarPorApi,idArticulo,idUbicacion,saldo} from './ayudas'
import {IDS} from './plano'

test.use({storageState:sesionDe('encargado')})
test('ocupación con medidas parciales, cambio de saldo, recarga y colores opcionales',async({page})=>{
  const api=page.request
  const codigo='P01-E02-N01-C01', barras='7790000120401' // propio: otras pruebas guardan PEL-3 y cambian el volumen total
  const boton=(name:string)=>page.getByRole('button',{name,exact:true})
  const tabla=page.locator('.ocupacion tbody tr').first()
  const abrir=async()=>{
    await page.goto('/deposito')
    await boton('Ocupación').click()
    await expect(tabla).toBeVisible()
  }
  const sacar=async(cantidad:number)=>{
    const r=await api.post('/api/stock/movimientos',{data:{articuloId:await idArticulo(api,barras),cantidad,desdeId:await idUbicacion(api,codigo)}})
    expect(r.ok(),await r.text()).toBe(true)
  }
  await guardarPorApi(api,codigo,barras,2)
  try {
    await abrir()
    await expect(tabla).toContainText('Sin determinar')
    await page.locator('.ocupacion summary').click()
    await page.locator('#oc-codigo').fill(barras)
    await boton('Buscar producto').click()
    await page.locator('#oc-origen').selectOption('Medida')
    for(const k of ['ancho','alto','fondo']) await page.locator('#oc-'+k).fill('10')
    await boton('Guardar medidas').click()
    await expect(tabla).toContainText('0,002')
    await abrir()
    await expect(tabla).toContainText('0,002')
    const color=page.locator('[data-id="'+IDS.modular+'"] [data-ocupacion]').first()
    await expect(color).toBeVisible()
    await page.getByLabel('Colorear plano').uncheck()
    await expect(color).toHaveCount(0)
    await page.getByLabel('Colorear plano').check()
    await boton('3D').click()
    await expect(page.locator('.vista3d canvas').first()).toBeVisible()
    await sacar(2)
    await boton('Actualizar saldos').click()
    await expect(tabla).not.toContainText('0,002')
    expect(await saldo(api,codigo,barras)).toBe(0)
    await boton('Ocultar ocupación').click()
    await expect(tabla).toHaveCount(0)
  } finally {
    // Aunque falle a mitad de camino, no deja nada guardado: el nicho lo usan otras pruebas.
    const queda=await saldo(api,codigo,barras)
    if(queda>0) await sacar(queda)
  }
})
