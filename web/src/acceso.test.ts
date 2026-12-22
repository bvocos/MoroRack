import { describe, expect, it } from 'vitest'
import { desvio } from './acceso'
import type { Persona } from './sesion'

const persona = (cambios: Partial<Persona> = {}): Persona => ({
  id: '1', nombre: 'Prueba', usuario: 'prueba', perfil: 'armador', permisos: [], debeCambiarPassword: false, ...cambios,
})

describe('desvio', () => {
  it('sin sesión sólo se ve el ingreso', () => {
    expect(desvio('/', {}, null)).toBe('/ingresar')
    expect(desvio('/ingresar', { publica: true }, null)).toBeNull()
  })
  it('con la contraseña provisoria sólo se puede cambiarla', () => {
    const p = persona({ debeCambiarPassword: true })
    expect(desvio('/', {}, p)).toBe('/mi-password')
    expect(desvio('/mi-password', {}, p)).toBeNull()
  })
  it('respeta el permiso y el perfil', () => {
    expect(desvio('/auditoria', { permiso: 'auditoria.ver' }, persona())).toBe('/')
    expect(desvio('/auditoria', { permiso: 'auditoria.ver' }, persona({ permisos: ['auditoria.ver'] }))).toBeNull()
    expect(desvio('/usuarios', { soloAdministrador: true }, persona())).toBe('/')
    expect(desvio('/usuarios', { soloAdministrador: true }, persona({ perfil: 'administrador' }))).toBeNull()
  })
})
