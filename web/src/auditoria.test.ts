import { expect, it } from 'vitest'
import { lineas, type Registro } from './auditoria'

const registro = (accion: string, detalle: object): Registro =>
  ({ id: 1, fechaHora: '', usuario: 'admin', accion, entidad: 'Usuario', descripcion: '', detalleJson: JSON.stringify(detalle) })

it('muestra los cambios en palabras', () => {
  expect(lineas(registro('Cambio', { Perfil: { antes: 'armador', ahora: 'recepcion' }, Activo: { antes: true, ahora: false }, Contraseña: { antes: null, ahora: 'cambiada' } })))
    .toEqual(['Perfil: armador → recepcion', 'Activo: sí → no', 'Contraseña: cambiada'])
})
it('en un alta omite lo vacío', () => {
  expect(lineas(registro('Alta', { Nombre: { antes: null, ahora: 'Fabio' }, AjustesJson: { antes: null, ahora: '{}' } }))).toEqual(['Nombre: Fabio'])
})
