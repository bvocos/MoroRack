import { expect, it } from 'vitest'
import { espacioMueble, errorCambio, errorHuecos, perimetro, preparar } from './perimetro'
import { mover, ubicar } from './movimiento'
import { fila } from './modelo'
import { planoEjemplo } from './ejemplo'
import { girarDocumento } from './giro'
import { grillaDentro } from './escena'

const plano = { ancho: 10, largo: 10 }
const e = { x: 2, y: 5, ancho: 2, profundidad: 1, rotacion: 0 }
const rect = preparar(perimetro(plano), e)
const hueco = [{ x: 4, y: 4 }, { x: 4.1, y: 4 }, { x: 4.1, y: 7 }, { x: 4, y: 7 }]
const conHueco = { ...plano, exclusiones: [hueco] }

it('admite contacto y rechaza giros o ampliaciones que cruzan la pared', () => {
  const p = { x: 1, y: 0.5 }
  expect(rect.valida(p)).toBe(true)
  for (const cambio of [{ rotacion: 45 }, { profundidad: 1.01 }, { ancho: 2.001 }])
    expect(preparar(perimetro(plano), { ...e, ...cambio }).valida(p)).toBe(false)
})

it('frena y desliza incluso sin imán', () => {
  expect(mover(rect,e,{ x: -100, y: 8 },0).punto).toEqual({ x: 1, y: 8 })
  const p = { x: 1.05, y: 0.57 }
  expect(mover(rect,e,p,0).punto.y).toBeCloseTo(p.y)
  const ajuste = mover(rect,e,p)
  expect(ajuste.punto).toEqual({ x: 1, y: 0.5 })
  expect(ajuste.guias).toHaveLength(2)
})

it('no atraviesa exclusiones finas aunque el destino sea válido', () => {
  const s = preparar(perimetro(conHueco), e)
  expect(mover(s,e,{ x: 8, y: 5 }).punto.x).toBe(3)
  expect(preparar(perimetro(conHueco), { ...e, profundidad: 5 }).valida({ x: 3.5, y: 5 })).toBe(false)
  const exterior = [{ x: 0, y: 0 }, { x: 10, y: 0 }, { x: 10, y: 10 }, { x: 0, y: 10 }]
  expect(grillaDentro(exterior,1,[hueco]).filter(([,y,,v]) => y === 5 && v === 5))
    .toEqual([[0,5,4,5],[4.1,5,10,5]])
})

it('detecta un entrante entre esquinas con centro interior', () => {
  const contorno = [[0,0],[4,0],[4,7],[4.1,7],[4.1,0],[10,0],[10,10],[0,10]].map(([x,y]) => ({ x: x!, y: y! }))
  const s = preparar(perimetro({ ...plano, contorno }),e)
  expect(s.valida({ x: 3.5, y: 5 })).toBe(false)
  expect(mover(s,e,{ x: 9, y: 5 },0).punto.x).toBe(3)
})

it('desliza sobre una diagonal y permite despegarse', () => {
  const s = preparar(perimetro({ ...plano, contorno: [{ x: 0, y: 0 }, { x: 10, y: 0 }, { x: 0, y: 10 }] }),e)
  const p = mover(s,e,{ x: 7, y: 5 },0).punto
  expect(p.x + p.y).toBeCloseTo(8.5)
  expect(p.y).toBeLessThan(5)
  expect(mover(s,p,e,0).punto.x).toBeCloseTo(2)
})

it('crea solo si existe lugar y permite recuperar un mueble antiguo', () => {
  expect(ubicar(preparar(perimetro(plano), { ...e, ancho: 11 }),e)).toBeNull()
  const fuera = { x: -9, y: 0 }
  expect(rect.valida(ubicar(rect,fuera)!)).toBe(true)
  expect(mover(rect,fuera,e).punto).toEqual(e)
})

it('valida exclusiones y rechaza cambios de plano, copias y estados inválidos', () => {
  expect(errorHuecos(conHueco)).toBeNull()
  expect(errorHuecos({ ...conHueco, exclusiones: [hueco,hueco] })).toBeTruthy()
  let id = 0
  const doc = planoEjemplo(() => String(++id))
  expect(errorCambio({ ...doc, estanterias: [] },doc)).toBeNull()
  const d = structuredClone(doc)
  d.estanterias.push({ ...d.estanterias[0]!, id: 'copia', x: -1 })
  expect(errorCambio(doc,d)).toBeTruthy()
  expect(errorCambio(d,doc)).toBeNull()
  d.estanterias.pop()
  d.plano.contorno = null
  d.plano.ancho = 0.1
  expect(errorCambio(doc,d)).toBeTruthy()
  Object.assign(d.plano,conHueco)
  girarDocumento(d,90)
  expect(d.plano.exclusiones?.[0]?.[0]).toEqual({ x: 6, y: 4 })
})
it('barre contra muebles, desliza y permite corregir solapes históricos', () => {
  let id = 0
  const d = planoEjemplo(() => String(++id))
  Object.assign(d.plano, plano, { contorno:null, exclusiones:[] })
  const a = { ...d.estanterias[0]!, ...e }
  const b = { ...a, id:'otro', x:5, profundidad:6 }
  d.estanterias = [a,b]
  const s = espacioMueble(d,a)
  expect(mover(s,a,{x:9,y:6},0).punto).toEqual({x:3,y:6})
  expect(ubicar(espacioMueble(d,{...a,id:'copia'}),a)).toBeTruthy()
  const base = {...a, x:2, y:2, rotacion:37}
  const libre = {...d,estanterias:[base]}
  const enFila = [base,...fila(base,3,0,()=>String(++id))]
  expect(errorCambio(libre,{...d,estanterias:enFila})).toBeNull()
  expect(errorCambio(d,{...d,estanterias:[a,b,...fila(a,2,0,()=>String(++id))]})).toBeTruthy()
  expect(errorCambio(d,{...d,estanterias:[{...a,x:3,rotacion:20},b]})).toBeTruthy()
  a.x = 3.5
  const cambio = (x:number) => errorCambio(d,{...d,estanterias:[{...a,x},b]})
  expect(cambio(3.3)).toBeNull()
  expect(cambio(3.7)).toBeTruthy()
  b.rotacion = 45
  expect(espacioMueble(d,{...a,id:'nuevo'}).valida(b)).toBe(false)
})
