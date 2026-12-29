import { describe, expect, it } from 'vitest'
import { cuentaDiferencia } from './ajustes'

describe('la cuenta de la diferencia al aprobar', () => {
  it('resta las vendidas sin salir y suma lo pagado sin retirar a Dux', () => {
    expect(cuentaDiferencia({ contado: 12, vendidasSinSalir: 1, dux: 10, pendiente: 0, diferencia: 1 })).toBe('12 contadas − 1 vendidas sin salir − (Dux 10) = +1')
    expect(cuentaDiferencia({ contado: 3, vendidasSinSalir: 0, dux: 4, pendiente: 1.5, diferencia: -2.5 })).toBe('3 contadas − (Dux 4 + 1,5 pagado sin retirar) = -2,5')
  })
  it('sin stock de Dux lo dice', () => {
    expect(cuentaDiferencia({ contado: 2, vendidasSinSalir: 0, dux: null, pendiente: 0, diferencia: 2 })).toBe('2 contadas − (Dux s/d) = +2')
  })
})
