import {expect,test} from '@playwright/test'
import {apiDe} from './ayudas'
import {sesionDe} from './entorno'

test.use({storageState:sesionDe('admin')})
test('importar imagen, calibrar y guardar solo en la planta seleccionada',async({page},info)=>{
  const api=await apiDe('admin')
  const nombre='Raster '+info.project.name
  const ruta='/api/deposito/plantas'
  const original=await (await api.get('/api/deposito')).json()
  const {id}=await (await api.post(ruta,{data:{nombre,establecimiento:'Principal',orden:2,elevacion:5}})).json()
  try{
    await page.goto('/deposito?plantaId='+id)
    const boton=(name:string)=>page.getByRole('button',{name,exact:true})
    await expect(page.getByRole('button',{name:/Importar PDF/})).toBeEnabled()
    const archivo=page.locator('input[accept*=".pdf"]')
    for(const formato of ['png','jpeg','webp']){
      const url=await page.evaluate(tipo=>{
        const c=document.createElement('canvas')
        c.width=400;c.height=500
        const ctx=c.getContext('2d')!
        ctx.fillStyle='#fff';ctx.fillRect(0,0,400,500)
        ctx.strokeStyle='#f00';ctx.lineWidth=8;ctx.strokeRect(40,50,320,400)
        return c.toDataURL('image/'+tipo)
      },formato)
      await archivo.setInputFiles({name:'plano.'+formato,mimeType:'image/'+formato,buffer:Buffer.from(url.split(',')[1]!,'base64')})
      await expect(page.getByText('4 vértices',{exact:true})).toBeVisible()
      if(formato==='webp' && !process.env.PLANO_RASTER)break
      await page.keyboard.press('Escape')
      await expect(boton('Aplicar contorno')).toHaveCount(0)
    }
    const pdf=process.env.PLANO_RASTER
    if(pdf){
      await archivo.setInputFiles(pdf)
      // El remuestreo del PDF varía con la densidad de pantalla. Comprobamos los límites en píxeles.
      const borde=page.getByLabel('Previsualización del perímetro').locator('polygon').first()
      await expect(borde).toBeVisible()
      const caja=await borde.evaluate(el=>{
        const {width,height}=(el as SVGPolygonElement).getBBox()
        return {width,height}
      })
      expect(Math.abs(caja.width-245)).toBeLessThan(10)
      expect(Math.abs(caja.height-758)).toBeLessThan(12)
    }
    await expect(page.getByText('Destino · Principal · '+nombre)).toBeVisible()
    const svg=page.getByLabel('Previsualización del perímetro')
    async function tocar(x:number,y:number){
      const p=await svg.evaluate((el,[x,y])=>{
        const s=el as SVGSVGElement
        const punto=new DOMPoint(x,y).matrixTransform(s.getScreenCTM()!)
        const caja=s.getBoundingClientRect()
        return {x:punto.x-caja.left,y:punto.y-caja.top}
      },[x,y] as const)
      await svg.click({position:p})
    }
    await expect(boton('Aplicar contorno')).toBeDisabled()
    if(pdf){
      await boton('Ampliar perímetro').click()
      await expect(boton('Ver página completa')).toBeVisible()
      await tocar(397,1000)
      const tono=await page.getByLabel('Color del perímetro').inputValue()
      const rgb=parseInt(tono.slice(1),16)
      expect(rgb>>16).toBeGreaterThan(190)
      expect(Math.max((rgb>>8)&255,rgb&255)).toBeLessThan(85)
    }else await tocar(40,100)
    await boton('Calibrar con dos puntos').click()
    if(pdf){await tocar(450,800);await tocar(450,1100)}
    else {await tocar(100,100);await tocar(100,400)}
    await page.getByLabel('Distancia real (m)').fill('6')
    await expect(boton('Aplicar contorno')).toBeEnabled()
    await page.getByText('Corregir vértices y exclusiones').click()
    const huecos=page.getByLabel('Exclusiones nuevas')
    await huecos.fill('0;0\n1;1')
    await expect(boton('Aplicar contorno')).toBeDisabled()
    await huecos.fill(pdf?'450;800\n500;800\n500;900\n450;900':'100;100\n150;100\n150;200\n100;200')
    await expect(boton('Aplicar contorno')).toBeEnabled()
    expect((await (await api.get('/api/deposito?plantaId='+id)).json()).plano).toBeNull()
    await boton('Aplicar contorno').click()
    const guardado=page.waitForResponse(r=>r.request().method()==='PUT'&&r.url().includes('/deposito?plantaId='+id))
    await boton(info.project.name==='celular'?'Guardar plano':'Guardar').click({timeout:8000})
    expect((await guardado).ok()).toBeTruthy()
    const plano=(await (await api.get('/api/deposito?plantaId='+id)).json()).plano
    expect(plano.exclusiones).toHaveLength(1)
    if(pdf){
      expect(Math.abs(plano.ancho-4.9)).toBeLessThan(.3)
      expect(Math.abs(plano.largo-15.16)).toBeLessThan(.7)
    }
    expect(plano.contorno.length).toBeGreaterThanOrEqual(4)
    expect(await (await api.get('/api/deposito')).json()).toEqual(original)
  }finally{await api.delete(ruta+'/'+id);await api.dispose()}
})

for(const orden of ['edición','dibujar primero','calibrar primero']){
test('trazado manual · '+orden,async({page},info)=>{
  const api=await apiDe('admin')
  const ruta='/api/deposito/plantas'
  const nombre='Manual '+info.project.name
  const {id}=await (await api.post(ruta,{data:{nombre,establecimiento:'Principal',orden:2,elevacion:5}})).json()
  try{
    const boton=(name:string)=>page.getByRole('button',{name,exact:true})
    await page.goto('/deposito?plantaId='+id)
    await expect(page.getByRole('button',{name:/Importar PDF/})).toBeEnabled()
    const url=await page.evaluate(()=>{
      const c=document.createElement('canvas')
      c.width=400;c.height=400
      return c.toDataURL()
    })
    await page.locator('input[accept*=".pdf"]').setInputFiles({name:'manual.png',mimeType:'image/png',buffer:Buffer.from(url.split(',')[1]!,'base64')})
    const svg=page.getByLabel('Previsualización del perímetro')
    const aplicar=boton('Aplicar contorno')
    const posicion=async(x:number,y:number)=>{
      await svg.scrollIntoViewIfNeeded()
      return svg.evaluate((el,[x,y])=>{
        const p=new DOMPoint(x,y).matrixTransform((el as SVGSVGElement).getScreenCTM()!)
        return {x:p.x,y:p.y}
      },[x,y] as const)
    }
    async function marcar(x:number,y:number){
      const p=await posicion(x,y)
      if(info.project.name==='celular')await page.touchscreen.tap(p.x,p.y)
      else await page.mouse.click(p.x,p.y)
    }
    if(orden!=='edición'){
      const vertices=page.getByLabel('Vértices',{exact:true})
      const exclusiones=page.getByLabel('Exclusiones nuevas')
      const bloque='90;90\n150;90\n150;140\n90;140'
      async function dibujar(){
        await boton('Trazado manual').click()
        for(const [x,y] of [[50,50],[350,50],[350,200],[250,200],[250,350],[50,350]] as const)await marcar(x,y)
        await boton('Cerrar polígono').click()
        await page.getByText('Corregir vértices y exclusiones').click()
        await exclusiones.fill(bloque)
        await expect(page.getByText(/6 vértices/)).toBeVisible()
      }
      async function calibrar(){
        await boton('Calibrar con dos puntos').click()
        await marcar(50,100);await marcar(350,100)
        await page.getByLabel('Distancia real (m)').fill('6')
      }
      if(orden==='calibrar primero')await calibrar()
      await dibujar()
      const original=await vertices.inputValue()
      if(orden==='dibujar primero')await calibrar()
      await expect(vertices).toHaveValue(original)
      await expect(aplicar).toBeEnabled()
      const antes=await svg.boundingBox()
      const pie=await aplicar.boundingBox()
      await boton('Recalibrar').click()
      await marcar(110,110)
      await boton('Desplazar').click()
      await boton('Trazado manual').click()
      await expect(svg).toBeInViewport({ratio:.98})
      await expect(aplicar).toBeInViewport({ratio:.98})
      expect((await svg.boundingBox())?.y).toBe(antes?.y)
      expect((await aplicar.boundingBox())?.y).toBe(pie?.y)
      await expect(vertices).toHaveValue(original,{timeout:1500})
      await expect(exclusiones).toHaveValue(bloque)
      await expect(svg.locator('circle[fill="#135ee0"]')).toHaveCount(2)
      await expect(aplicar).toBeEnabled()
    }else{
      await boton('Trazado manual').click()
      await marcar(50,50);await marcar(350,350)
      await boton('Calibrar con dos puntos').click()
      await marcar(50,100);await marcar(350,100)
      await page.getByLabel('Distancia real (m)').fill('6')
      await expect(svg.locator('circle[fill="#135ee0"]')).toHaveCount(2)
      await expect(aplicar).toBeDisabled()
      await expect(page.getByText(/Hay 2 vértices/)).toBeVisible()
      await expect(page.getByText(/2\/2 puntos · Escala lista/)).toBeVisible()
      await marcar(350,50)
      await expect(svg.locator('circle[fill="#135ee0"]')).toHaveCount(2,{timeout:1500})
      await marcar(50,350)
      await expect(page.getByText(/El perímetro está abierto/)).toBeVisible()
      await expect(aplicar).toBeDisabled()
      await boton('Cerrar polígono').click()
      await expect(page.getByText(/se cruzan/)).toBeVisible()
      await expect(aplicar).toBeDisabled()
      await boton('Nuevo perímetro').click()
      await page.getByLabel('Ajuste ortogonal').check()
      await marcar(50,50);await marcar(350,54);await marcar(345,350);await marcar(50,350)
      await marcar(50,50)
      await expect(aplicar).toBeEnabled()
      await marcar(50,50)
      await boton('Insertar').click()
      await expect(page.getByText(/5 vértices/)).toBeVisible()
      await boton('Eliminar').click()
      await boton('Deshacer').click()
      await expect(page.getByText(/5 vértices/)).toBeVisible()
      const arrastrar=async()=>{
        const p=await posicion(200,50)
        await page.mouse.move(p.x,p.y)
        await page.mouse.down()
        await page.mouse.move(p.x,p.y+35,{steps:4})
        await page.mouse.up()
      }
      await page.getByLabel('Ajuste ortogonal').uncheck()
      await arrastrar()
      await boton('Deshacer').click()
      await expect(page.getByText(/5 vértices/)).toBeVisible()
      await boton('Acercar').click()
      const vista=await svg.getAttribute('viewBox')
      await boton('Desplazar').click()
      const centro=await posicion(200,200)
      await page.mouse.move(centro.x,centro.y);await page.mouse.down()
      await page.mouse.move(centro.x+30,centro.y);await page.mouse.up()
      await expect(svg).not.toHaveAttribute('viewBox',vista!)
      await page.getByRole('slider',{name:/Tolerancia/}).press('ArrowRight')
      await expect(aplicar).toBeEnabled()
      await expect(page.getByLabel('Distancia real (m)')).toHaveValue('6')
    }
    await aplicar.click()
    const guardado=page.waitForResponse(r=>r.request().method()==='PUT'&&r.url().includes('/deposito?plantaId='+id))
    await boton(info.project.name==='celular'?'Guardar plano':'Guardar').click({timeout:8000})
    expect((await guardado).ok()).toBeTruthy()
    const plano=(await (await api.get('/api/deposito?plantaId='+id)).json()).plano
    const lectura=page.waitForResponse(r=>r.request().method()==='GET'&&r.url().endsWith('/api/deposito?plantaId='+id))
    await page.reload()
    expect((await (await lectura).json()).plano).toEqual(plano)
    await expect(page.getByLabel('Planta del plano')).toHaveValue(id)
    expect(plano.contorno).toHaveLength(orden==='edición'?5:6)
    if(orden!=='edición')expect(plano.exclusiones).toHaveLength(1)
    expect(Math.abs(plano.ancho-6)).toBeLessThan(.15)
  }finally{await api.delete(ruta+'/'+id);await api.dispose()}
})

}
