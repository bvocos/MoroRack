import { expect, it } from 'vitest'
import { planoEjemplo } from './ejemplo'
import { avisos } from './modelo'
import { huecos, errorContenedores, type Contenedor } from './contenedores'
import { incidencias } from './incidencias'

function ejemplo() {
  let id=0
  return planoEjemplo(()=>String(++id))
}

it('distingue advertencias, vincula ambos muebles y no cambia el documento',()=>{
  const d=ejemplo()
  const [a,b]=[d.estanterias[0]!,d.estanterias[1]!]
  a.sectorId=null
  b.x=a.x
  b.y=a.y
  d.zonas[0]!.codigo=' '
  d.zonas[1]!.codigo=huecos(a)[0]!.codigo
  const antes=structuredClone(d)
  const lista=incidencias(d,avisos(d),[])
  expect(lista.some(i=>i.aviso && i.objetivos[0]?.id===a.id)).toBe(true)
  expect(lista.some(i=>!i.aviso && i.texto.includes('superponen') && i.objetivos.length===2)).toBe(true)
  expect(lista.some(i=>i.texto.includes('sin código') && i.objetivos[0]?.id===d.zonas[0]!.id)).toBe(true)
  expect(lista.some(i=>i.texto.includes('repetido') && i.objetivos.length===2)).toBe(true)
  expect(d).toEqual(antes)
})

it('muestra errores simultáneos de contenedores y conserva el primer rechazo al editar',()=>{
  const d=ejemplo()
  const e=d.estanterias[0]!
  const h=huecos(e)[0]!
  const c:Contenedor={id:'a',codigo:'CT-01',tipo:'Cajon',ancho:5,alto:5,fondo:5,apilable:true,x:0,z:0,destino:h.destino,conStock:true}
  d.contenedores=[c,{...c,id:'b',codigo:'CT-02'},{...c,id:'c',codigo:'CT-03',x:h.ancho+1}]
  const lista=incidencias(d,avisos(d),[])
  const primero=errorContenedores(d.contenedores,[h])
  expect(primero).toContain('excede')
  expect(lista.filter(i=>i.texto.includes('CT-01') && i.texto.includes('superponen'))).toHaveLength(1)
  expect(lista.find(i=>i.texto.includes('excede'))?.objetivos[0]?.destino).toEqual(h.destino)
  expect(c.conStock).toBe(true)
})
