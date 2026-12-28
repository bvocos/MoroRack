import { describe, expect, it } from 'vitest'
import {
  cantidadEscrita, conUbicacion, falta, indicacion, leerCantidad, limpiarLectura, nombreCompleto, nombresDistintos, barrasMasChico, pasoInicial, pedidoDe, variante, verCantidad,
  type FichaUbicacion,
} from './stock'

const lugar = (codigo: string, tipo: FichaUbicacion['tipo'] = 'rack'): FichaUbicacion => ({
  id: `id-${codigo}`, codigo, tipo, descripcion: '', activa: true, estanteriaId: null, zonaId: null,
})

describe('cantidades', () => {
  it('acepta coma o punto decimal, hasta tres decimales', () => {
    expect(leerCantidad('1,5')).toBe(1.5)
    expect(leerCantidad(' 2.25 ')).toBe(2.25)
    expect(leerCantidad('0,125')).toBe(0.125)
    expect(leerCantidad(',5')).toBe(0.5)
    expect(leerCantidad('12')).toBe(12)
    expect(leerCantidad('1000000')).toBe(1_000_000)
  })

  it('rechaza lo que no es una cantidad válida', () => {
    for (const malo of ['', '0', '0,0', '-1', '1,2345', '1.000,5', '1,000.5', 'abc', '1e3', '1000001', '1,'])
      expect(leerCantidad(malo), malo).toBeNull()
  })

  it('«1.000» es uno: no hay separador de miles', () => {
    expect(leerCantidad('1.000')).toBe(1)
  })

  it('se muestra con coma', () => {
    expect(verCantidad(1.5)).toBe('1,5')
    expect(verCantidad(0.125)).toBe('0,125')
    expect(verCantidad(1500)).toBe('1.500')
  })

  it('«*3» o «x2,5» en el campo de lectura fija la cantidad del próximo producto', () => {
    expect(cantidadEscrita('*3')).toBe(3)
    expect(cantidadEscrita('x2,5')).toBe(2.5)
    expect(cantidadEscrita(' × 4 ')).toBe(4)
    expect(cantidadEscrita('X10')).toBe(10)
    expect(cantidadEscrita('3')).toBeNull()
    expect(cantidadEscrita('*0')).toBeNull()
    expect(cantidadEscrita('XL-REM')).toBeNull()
  })
})

describe('lecturas de pistola', () => {
  it('saca el Enter, el Tab, los caracteres de control y el prefijo AIM', () => {
    expect(limpiarLectura('P01-E01-N02\r\n')).toBe('P01-E01-N02')
    expect(limpiarLectura('779000000415\t')).toBe('779000000415')
    expect(limpiarLectura(']C1JO002')).toBe('JO002')
    expect(limpiarLectura('  ab\x1dcd ')).toBe('abcd')
  })
})

describe('pasos', () => {
  it('guardar: la ubicación primero y después los productos; otra ubicación la reemplaza', () => {
    let p = pasoInicial('guardar')
    expect(falta(p)).toMatch(/donde vas a guardar/)
    expect(pedidoDe(p, 'a', 1)).toBeNull()
    p = conUbicacion(p, lugar('P01-E01-N01'))
    expect(indicacion(p)).toBe('Escaneá los productos que guardás en P01-E01-N01.')
    expect(pedidoDe(p, 'a', 2)).toEqual({ articuloId: 'a', cantidad: 2, desdeId: null, haciaId: 'id-P01-E01-N01' })
    p = conUbicacion(p, lugar('CUARENTENA', 'zona'))
    expect(pedidoDe(p, 'a', 1)?.haciaId).toBe('id-CUARENTENA')
  })

  it('retirar: sale de la ubicación escaneada', () => {
    const p = conUbicacion(pasoInicial('retirar'), lugar('P01-E03-N01-C02', 'cajones'))
    expect(pedidoDe(p, 'a', 0.5)).toEqual({ articuloId: 'a', cantidad: 0.5, desdeId: 'id-P01-E03-N01-C02', haciaId: null })
  })

  it('mover: de dónde sale, a dónde va, y una tercera ubicación empieza de nuevo', () => {
    let p = conUbicacion(pasoInicial('mover'), lugar('P01-E01-N01'))
    expect(falta(p)).toBe('Ahora escaneá a dónde va lo de P01-E01-N01.')
    // Escanear dos veces la misma no la toma como destino.
    expect(conUbicacion(p, lugar('P01-E01-N01')).destino).toBeNull()
    p = conUbicacion(p, lugar('P01-E02-N01-C03', 'modular'))
    expect(pedidoDe(p, 'a', 1)).toMatchObject({ desdeId: 'id-P01-E01-N01', haciaId: 'id-P01-E02-N01-C03' })
    p = conUbicacion(p, lugar('P02-E01-N01'))
    expect([p.origen?.codigo, p.destino]).toEqual(['P02-E01-N01', null])
  })

  it('nombres de artículo con y sin variantes', () => {
    expect(variante({ talle: '41.5', color: 'Blanco' })).toBe('Talle 41.5, Blanco')
    expect(variante({ talle: null, color: null })).toBe('')
    expect(nombreCompleto({ nombre: 'Pelota Ultra', talle: null, color: 'Chocolate' })).toBe('Pelota Ultra Chocolate')
    // Sin el código de Dux; con el código de barras más chico.
    expect(nombreCompleto({ nombre: 'Paleta', talle: '41.5', color: 'Blanco', codigosBarra: ['7790000000017', '12345', '99999'] })).toBe('Paleta 41.5 Blanco · 12345')
    expect(barrasMasChico([])).toBeNull()
  })

  it('nombres distintos: si dos se ven iguales se agrega la marca y, si hace falta, la categoría', () => {
    const n = nombresDistintos([
      { id: '1', nombre: 'Grip', marcaLocal: 'Bullpadel', categoriaLocal: 'Accesorios' },
      { id: '2', nombre: 'Grip', marcaLocal: 'Head', categoriaLocal: 'Accesorios' },
      { id: '3', nombre: 'Bolso', marcaLocal: 'Head', categoriaLocal: 'Bolsos' },
      { id: '4', nombre: 'Bolso', marcaLocal: 'Head', categoriaLocal: 'Mochilas' },
      { id: '5', nombre: 'Gorra', codigosBarra: ['1'] },
      { id: '6', nombre: 'Gorra', codigosBarra: ['2'] },
    ])
    expect([...n.values()]).toEqual(['Grip · Bullpadel', 'Grip · Head', 'Bolso · Head · Bolsos', 'Bolso · Head · Mochilas', 'Gorra · 1', 'Gorra · 2'])
  })
})
