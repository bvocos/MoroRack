import { describe, expect, it } from 'vitest'
import { proximoModulo, type Modulo } from './modulos'

const modulo = (clave: string, fase: number, estado: Modulo['estado']): Modulo => ({ clave, nombre: clave, descripcion: '', fase, estado })

describe('proximoModulo', () => {
  it('elige el planificado de menor fase', () => {
    const lista = [modulo('pedidos', 5, 'Planificado'), modulo('sistema', 0, 'Disponible'), modulo('usuarios', 1, 'Planificado')]
    expect(proximoModulo(lista)?.clave).toBe('usuarios')
  })
  it('no hay próximo si está todo disponible', () => {
    expect(proximoModulo([modulo('sistema', 0, 'Disponible')])).toBeUndefined()
  })
})
