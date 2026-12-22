import { describe, expect, it } from 'vitest'
import { ajustesDesde, permisosEfectivos } from './usuarios'

describe('ajustes de permisos', () => {
  const perfil = ['pedidos.ver', 'pedidos.armar']
  it('guarda sólo las diferencias con el perfil', () => {
    expect(ajustesDesde(perfil, ['pedidos.ver', 'auditoria.ver'])).toEqual({ 'auditoria.ver': true, 'pedidos.armar': false })
    expect(ajustesDesde(perfil, [...perfil])).toEqual({})
  })
  it('ida y vuelta da los mismos permisos', () => {
    const elegidos = ['pedidos.ver', 'auditoria.ver']
    expect(permisosEfectivos(perfil, ajustesDesde(perfil, elegidos)).sort()).toEqual([...elegidos].sort())
  })
})
