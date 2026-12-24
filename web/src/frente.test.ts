import { describe, expect, it } from 'vitest'
import { armarFrente, resumenContenido, seVeDesde, type Lugar } from './frente'
import { ubicaciones3D } from './deposito/escena'
import type { Estanteria } from './deposito/modelo'
import { textoLocal, type ArticuloStock } from './stock'

const estanteria = (rotacion = 0, cambios: Partial<Estanteria> = {}): Estanteria => ({
  id: 'e', pasillo: 1, numero: 2, x: 5, y: 5, rotacion, ancho: 2, profundidad: 0.6, alto: 2, niveles: 3, posicionesPorNivel: 2, sectorId: null, ...cambios,
})

const articulo = (nombre: string) => ({ id: nombre, nombre }) as unknown as ArticuloStock

/** Los lugares como los devuelve /stock/lugares, con los códigos que dibuja el 3D. */
function lugaresDe(e: Estanteria, contenido: Record<string, number> = {}): Lugar[] {
  return ubicaciones3D(e).map(u => {
    const [, n, c] = u.codigo.match(/-N(\d\d)(?:-C(\d\d))?$/)!
    const nivel = Number(n), posicion = Number(c ?? 1)
    return {
      ubicacion: { id: u.codigo, codigo: u.codigo, tipo: 'rack', descripcion: '', activa: true, estanteriaId: e.id, zonaId: null },
      nivel, posicion, caraB: false, cara: null,
      contenido: contenido[u.codigo] ? [{ articulo: articulo('Paleta'), cantidad: contenido[u.codigo]! }] : [],
    } as Lugar
  })
}

describe('el frente de un mueble', () => {
  it('muestra los niveles de arriba hacia abajo y los espacios de izquierda a derecha', () => {
    const e = estanteria()
    const secciones = armarFrente(e, lugaresDe(e))
    expect(secciones).toHaveLength(1)
    expect(secciones[0]!.titulo).toBeNull()
    expect(secciones[0]!.filas.map(f => f.titulo)).toEqual(['Nivel 3', 'Nivel 2', 'Nivel 1'])
    for (const f of secciones[0]!.filas) expect(f.celdas.map(c => c.titulo)).toEqual(['Espacio 1', 'Espacio 2'])
  })

  it('no depende del giro del mueble', () => {
    const titulos = (g: number) => armarFrente(estanteria(g), lugaresDe(estanteria(g))).flatMap(s => s.filas.flatMap(f => f.celdas.map(c => c.lugar.ubicacion.codigo)))
    expect(titulos(90)).toEqual(titulos(0))
    expect(titulos(270)).toEqual(titulos(0))
  })

  it('marca los lugares con algo y dice qué hay', () => {
    const e = estanteria()
    const lugares = lugaresDe(e)
    const codigo = lugares[0]!.ubicacion.codigo
    const celdas = armarFrente(e, lugaresDe(e, { [codigo]: 3 })).flatMap(s => s.filas.flatMap(f => f.celdas))
    const llena = celdas.find(c => c.lugar.ubicacion.codigo === codigo)!
    expect(llena.ocupada).toBe(true)
    expect(llena.detalle).toBe('3 × Paleta')
    expect(celdas.filter(c => !c.ocupada).every(c => c.detalle === 'Vacío')).toBe(true)
  })
})

it('con doble acceso, desde cada lado se ve lo suyo y lo compartido', () => {
  expect(seVeDesde({ cara: 'A' }, 'A')).toBe(true)
  expect(seVeDesde({ cara: 'A' }, 'B')).toBe(false)
  expect(seVeDesde({ cara: 'AB' }, 'B')).toBe(true)
  expect(seVeDesde({ cara: null }, 'B')).toBe(true)
})

it('resume el contenido de un lugar en una línea', () => {
  expect(resumenContenido([])).toBe('Vacío')
  expect(resumenContenido([{ articulo: articulo('Paleta'), cantidad: 2 }, { articulo: articulo('Bolso'), cantidad: 3 }])).toBe('2 productos · 5')
})

it('dice lo del local según Dux, con el sobrante o sin dato', () => {
  expect(textoLocal(null)).toBeNull()
  expect(textoLocal({ cantidad: 4, sobrante: 0, sinDato: false })).toBe('Local: 4 (según Dux)')
  expect(textoLocal({ cantidad: 0, sobrante: 2, sinDato: false })).toBe('Local: 0 (según Dux), sobrante 2')
  expect(textoLocal({ cantidad: null, sobrante: 0, sinDato: true })).toBe('Local: sin dato (Dux no informa stock)')
})

it('un nicho con contenedores muestra sus contenedores en el mismo lugar', () => {
  const e = estanteria()
  const lugares = lugaresDe(e)
  const nicho = lugares[0]!
  const contenedor: Lugar = { ...nicho, dentroDe: nicho.ubicacion.codigo, ubicacion: { ...nicho.ubicacion, id: 'CT-1', codigo: 'CT-1', tipo: 'contenedor', descripcion: `Contenedor en ${nicho.ubicacion.codigo}` } }
  const filas = armarFrente(e, [contenedor, ...lugares.slice(1)])[0]!.filas
  const fila = filas.find(f => f.celdas.some(c => c.lugar.ubicacion.codigo === 'CT-1'))!
  expect(fila.celdas.find(c => c.lugar.ubicacion.codigo === 'CT-1')!.titulo).toBe(`Contenedor en ${nicho.ubicacion.codigo}`)
  expect(fila.titulo).toBe(`Nivel ${nicho.nivel}`)
})
