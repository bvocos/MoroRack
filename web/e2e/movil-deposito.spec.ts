import { expect, test, webkit, type Page } from '@playwright/test'
import { BASE, sesionDe } from './entorno'
import { IDS } from './plano'

const movil={storageState:sesionDe('encargado'),viewport:{width:390,height:844},deviceScaleFactor:3,hasTouch:true,isMobile:true}
test.use(movil)
async function comprobar(page:Page) {
  const errores:string[]=[]
  page.on('pageerror',e=>errores.push(e.message))
  page.on('console',m=>{if(/Shader Error|VALIDATE_STATUS|GL_INVALID|program not valid|WebGL: INVALID/i.test(m.text())) errores.push(m.text())})
  const boton=(name:string)=>page.getByRole('button',{name,exact:true})
  const comprobarAncho=async()=>{
    await expect.poll(()=>page.evaluate(()=>document.documentElement.scrollWidth-innerWidth)).toBeLessThanOrEqual(1)
    await expect.poll(()=>page.locator('.lienzo').evaluate(e=>e.getBoundingClientRect().bottom-innerHeight)).toBeLessThanOrEqual(1)
  }
  await page.goto('/deposito')
  await expect(page.locator('.estado-movil')).toContainText('Consulta')
  await boton('Menú principal').tap()
  await expect(page.getByRole('navigation',{name:'Principal'})).toBeVisible()
  await boton('Menú principal').tap()
  for(const [width,height] of [[320,568],[360,800],[430,932],[390,844]] as const) {
    await page.setViewportSize({width,height})
    await comprobarAncho()
    await expect(page.locator('.lienzo')).toBeVisible()
  }
  const rack=page.locator('[data-id="'+IDS.rack+'"]').first()
  await rack.tap()
  await expect(page.locator('.tirador')).toContainText('P01-E01')
  await page.locator('.tirador').tap()
  await expect(page.locator('#e-x')).toBeDisabled()
  await page.locator('.tirador').tap()
  await boton('Pantalla completa').tap()
  await expect(page.locator('.deposito.completa')).toBeVisible()
  await page.setViewportSize({width:844,height:390})
  await comprobarAncho()
  await expect(boton('Guardar')).toHaveCount(0)
  await boton('3D').tap()
  const canvas=page.locator('.vista3d canvas')
  await expect(canvas.or(page.locator('.sin-webgl')).first()).toBeVisible()
  if(await canvas.count()) {
    await expect(page.locator('#b3d-codigo')).toBeVisible()
    await boton('Opciones del plano').tap()
    const auto=boton('Transparencia automática')
    await auto.tap()
    await auto.tap()
    await boton('Desde arriba').tap()
    await page.locator('.fondo-opciones').tap({position:{x:5,y:10}})
    await page.setViewportSize({width:390,height:844})
    await comprobarAncho()
    await page.locator('#b3d-codigo').fill('P01-E01-N01-C01')
    await page.locator('#b3d-codigo').press('Enter')
    await expect(page.locator('.ficha')).toContainText('P01-E01-N01-C01')
    await page.locator('.plegar').tap()
    await expect(page.locator('.plegar')).toHaveAttribute('aria-expanded','false')
    await expect.poll(()=>canvas.evaluate(el=>Math.abs(el.clientWidth-el.parentElement!.clientWidth))).toBeLessThanOrEqual(1)
    console.log('WebGL2 activo', await canvas.evaluate(el=>(el as HTMLCanvasElement).getContext('webgl2')?.getContextAttributes()?.antialias))
  } else {
    console.log('Sin WebGL2, vista alternativa')
    await expect(page.locator('.sin-webgl svg.plano')).toBeVisible()
    expect(page.context().browser()?.browserType().name()).toBe('webkit')
  }
  await boton('Salir de pantalla completa').tap()
  await boton('2D').tap()
  await page.setViewportSize({width:820,height:1180})
  await expect(boton('Edición')).toBeVisible()
  expect(errores).toEqual([])
}
test('teléfono y tablet con controles táctiles',async({page})=>comprobar(page))
if(process.env.PROBAR_WEBKIT) test('WebKit móvil',async()=>{
  const motor=await webkit.launch({channel:undefined,args:[]})
  try { await comprobar(await motor.newPage({...movil,baseURL:BASE})) }
  finally { await motor.close() }
})
