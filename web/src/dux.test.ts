import { expect, it } from 'vitest'
import { hace, resumen, type Sincronizacion } from './dux'

const base: Sincronizacion = { id: 1, inicio: '', fin: '', estado: 'Exitosa', origen: '', leidos: 1500, nuevos: 0, cambiados: 0, dadosDeBaja: 0, error: null, pideConfirmacion: false }

it('dice hace cuánto fue', () => {
  const ahora = Date.parse('2026-12-22T15:00:00Z')
  expect(hace('2026-12-22T14:59:40Z', ahora)).toBe('recién')
  expect(hace('2026-12-22T14:48:00Z', ahora)).toBe('hace 12 min')
  expect(hace('2026-12-22T12:00:00Z', ahora)).toBe('hace 3 h')
  expect(hace('2026-12-21T12:00:00Z', ahora)).toBe('hace 1 día')
})
it('resume una sincronización', () => {
  expect(resumen(base)).toBe('1.500 artículos leídos: sin cambios.')
  expect(resumen({ ...base, nuevos: 2, dadosDeBaja: 1 })).toBe('1.500 artículos leídos: 2 nuevos, 1 dados de baja.')
  expect(resumen({ ...base, estado: 'Fallida', error: 'Dux rechazó el token.' })).toBe('Dux rechazó el token.')
})
