import {it,expect} from 'vitest'
import {vectorizar,escalaRaster,ortogonal} from './raster'

function plano(corte=false){
  const data=new Uint8ClampedArray(80*60*4)
  for(let x=0;x<80;x++)for(let y=0;y<60;y++){
    if(x>=8&&x<=70&&y>=7&&y<=50&&(x===8||x===70||y===7||y===50)){
      if(!corte||y!==7||x!==30)data.set([14,26,245,255],4*(y*80+x))
    }
  }
  data.set([14,26,245,255],4*2)
  data.set([14,26,245,255],4*(28*80+40))
  return {width:80,height:60,data}
}
it('ignora ruido y simplifica el borde interior según el color elegido',()=>{
  expect(vectorizar(plano(),'#0000ff',30,0,1).puntos).toEqual([{x:9,y:8},{x:70,y:8},{x:70,y:50},{x:9,y:50}])
  expect(vectorizar(plano(),'#0000ff',5,0,1).puntos).toHaveLength(0)
})
it('avisa si falta cerrar y solo une cortes a pedido',()=>{
  expect(vectorizar(plano(true),'#0000ff',30,0,1).aviso).toContain('discontinuidades')
  expect(vectorizar(plano(true),'#0000ff',30,1,1).puntos).toHaveLength(4)
})
it('calibra por distancia euclídea y rechaza puntos repetidos y medidas inválidas',()=>{
  const a={x:1,y:2},b={x:4,y:6}
  expect(escalaRaster([a,b],10)).toBe(2)
  expect(escalaRaster([a,a],2)).toBe(0)
  expect(escalaRaster([a,b],-1)).toBe(0)
})

it('recupera una franja que antes quedaba reducida a dos vértices',()=>{
  const im=plano()
  for(let y=14;y<60;y++)im.data.fill(0,y*80*4,(y+1)*80*4)
  for(let x=8;x<=70;x++)im.data.set([14,26,245,255],(14*80+x)*4)
  const r=vectorizar(im,'#0000ff',30,0,25)
  expect(r.puntos).toHaveLength(4)
  expect(r.aviso).toContain('redujo')
})
it('ajusta sobre el eje más próximo sin mover el origen',()=>{
  expect(ortogonal({x:1,y:3},{x:12,y:4})).toEqual({x:12,y:3})
  expect(ortogonal({x:1,y:3},{x:2,y:20})).toEqual({x:1,y:20})
})
