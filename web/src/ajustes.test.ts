import { describe, expect, it } from 'vitest'
import { csv, filaExcel, type AjusteDux } from './ajustes'

const ajuste = (cambios: Partial<AjusteDux> = {}): AjusteDux => ({
  id: '1', estado: 'Simulado', articuloId: 'a', nombre: 'Remera M Negro', talle: 'M', color: 'Negro', codItem: 'REM', dux: 4, pendiente: 0,
  contado: 5, deposito: 5, local: null, diferencia: 1, tipo: 'INGRESO', cantidad: 1, grande: false, contadoPor: 'bruno',
  contadoEn: '2026-12-28T12:00:00Z', vencido: false, motivo: null, codExterno: 'MORORACK-AJ-1', ...cambios,
})

describe('exportación de ajustes para cargar en Dux', () => {
  it('lleva la variante por talle y color, el tipo y la diferencia (nunca el total)', () => {
    expect(filaExcel(ajuste({ tipo: 'EGRESO', cantidad: 2.5, diferencia: -2.5, contado: 1.5 })))
      .toEqual(['REM', 'Remera M Negro', 'M', 'Negro', 'EGRESO', 2.5, 'MORORACK-AJ-1'])
  })
  it('usa coma decimal y no deja fórmulas', () => {
    const texto = csv([filaExcel(ajuste({ nombre: '=SUMA(A1)', cantidad: 1.25 }))])
    expect(texto.split('\r\n')[0]).toBe('"Código";"Producto";"Talle";"Color";"Tipo";"Cantidad";"Código externo"')
    expect(texto).toContain('"\'=SUMA(A1)"')
    expect(texto).toContain(';1,25;')
  })
})
