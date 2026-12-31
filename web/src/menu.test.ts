import { describe, expect, it } from 'vitest'
import { ACCESOS_CELULAR, CLAVE_PLEGADO, GRUPOS, gruposVisibles, guardarPlegado, leerPlegado, seccionActiva, type Permisos } from './menu'
import { abreTeclado, hayTeclado, ACHIQUE_TECLADO } from './interfaz'

const persona = (permisos: string[], administrador = false): Permisos => ({ puede: (p) => permisos.includes(p), esAdministrador: () => administrador })
const textos = (p: Permisos) => gruposVisibles(p).map((g) => [g.titulo, g.secciones.map((s) => s.texto)])

describe('menú principal', () => {
  it('ordena las secciones en tres grupos', () => {
    expect(GRUPOS.map((g) => [g.titulo, g.secciones.map((s) => s.texto)])).toEqual([
      ['Trabajo diario', ['Inicio', 'Pedidos', 'Stock', 'Local', 'Productos']],
      ['Depósito', ['Plano', 'Etiquetas']],
      ['Administración', ['Dux', 'Tienda Nube', 'Usuarios', 'Auditoría']],
    ])
  })

  it('cada persona ve sólo lo que sus permisos dejan, y un grupo vacío no aparece', () => {
    expect(textos(persona(['pedidos.ver', 'stock.ver']))).toEqual([['Trabajo diario', ['Inicio', 'Pedidos', 'Stock', 'Local']]])
    expect(textos(persona(['deposito.ver']))).toEqual([['Trabajo diario', ['Inicio']], ['Depósito', ['Plano']]])
    expect(textos(persona(['auditoria.ver']))).toEqual([['Trabajo diario', ['Inicio']], ['Administración', ['Auditoría']]])
  })

  it('Dux, Tienda Nube y Usuarios son sólo del Administrador, aunque otro tenga todos los permisos', () => {
    const todos = ['pedidos.ver', 'stock.ver', 'productos.ver', 'deposito.ver', 'deposito.etiquetas', 'auditoria.ver']
    expect(textos(persona(todos))[2]).toEqual(['Administración', ['Auditoría']])
    expect(textos(persona(todos, true))[2]).toEqual(['Administración', ['Dux', 'Tienda Nube', 'Usuarios', 'Auditoría']])
  })

  it('marca la sección también en las pantallas internas', () => {
    const s = GRUPOS.flatMap((g) => g.secciones)
    expect(seccionActiva('/', s)).toBe('/')
    expect(seccionActiva('/pedidos/123', s)).toBe('/pedidos')
    expect(seccionActiva('/stock/comparacion', s)).toBe('/stock')
    expect(seccionActiva('/local/nunca-exhibidos', s)).toBe('/local')
    expect(seccionActiva('/deposito', s)).toBe('/deposito')
    expect(seccionActiva('/deposito/etiquetas', s)).toBe('/deposito/etiquetas')
    expect(seccionActiva('/mi-password', s)).toBeNull()
    // Por tramos enteros: /pedidosx no es Pedidos.
    expect(seccionActiva('/pedidosx', s)).toBeNull()
  })

  it('sin permiso para la sección, no se marca otra', () => {
    const s = gruposVisibles(persona(['deposito.ver'])).flatMap((g) => g.secciones)
    expect(seccionActiva('/deposito/etiquetas', s)).toBe('/deposito')
    expect(seccionActiva('/pedidos/1', s)).toBeNull()
  })

  it('la barra del celular tiene Inicio, Pedidos y Stock', () => {
    expect(ACCESOS_CELULAR).toEqual(['/', '/pedidos', '/stock'])
  })

  it('recuerda si está plegado en ese navegador', () => {
    const datos = new Map<string, string>()
    const almacen = { getItem: (k: string) => datos.get(k) ?? null, setItem: (k: string, v: string) => { datos.set(k, v) } }
    expect(leerPlegado(almacen)).toBe(false)
    guardarPlegado(true, almacen)
    expect(datos.get(CLAVE_PLEGADO)).toBe('si')
    expect(leerPlegado(almacen)).toBe(true)
    guardarPlegado(false, almacen)
    expect(leerPlegado(almacen)).toBe(false)
  })

  it('sin almacenamiento, arranca desplegado y no falla', () => {
    const roto = { getItem: () => { throw new Error('bloqueado') }, setItem: () => { throw new Error('bloqueado') } }
    expect(leerPlegado(roto)).toBe(false)
    expect(() => guardarPlegado(true, roto)).not.toThrow()
  })
})

describe('teclado del celular', () => {
  it('sólo cuenta con un campo de texto enfocado y el alto visible achicado', () => {
    expect(hayTeclado(true, 844 - ACHIQUE_TECLADO - 1, 844)).toBe(true)
    expect(hayTeclado(true, 844 - 60, 844)).toBe(false) // la barra del navegador que aparece y desaparece
    expect(hayTeclado(false, 400, 844)).toBe(false)
  })

  it('abreTeclado sin DOM no confunde otras cosas con un campo', () => {
    expect(abreTeclado(null)).toBe(false)
  })
})
