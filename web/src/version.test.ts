import { afterEach, describe, expect, it, vi } from 'vitest'
import { alFallarLaCarga, avisoVersion, cargaBien, CLAVE_RECARGA, esFallaDeCarga, recargarAhora, registrarTrabajo, type Entorno } from './version'

function entorno(opciones: { responde?: boolean; ahora?: number } = {}) {
  const datos = new Map<string, string>()
  const recargas: string[] = []
  let ahora = opciones.ahora ?? 1_000_000
  const e: Entorno = {
    recargar: (d) => { recargas.push(d) },
    almacen: { getItem: k => datos.get(k) ?? null, setItem: (k, v) => { datos.set(k, v) }, removeItem: k => { datos.delete(k) } },
    servidorResponde: async () => opciones.responde ?? true,
    ahora: () => ahora,
  }
  return { e, datos, recargas, pasar: (ms: number) => { ahora += ms } }
}

const quitar: (() => void)[] = []
afterEach(() => {
  quitar.splice(0).forEach(q => q())
  Object.assign(avisoVersion, { visible: false, destino: '/', pendiente: [] })
})

describe('esFallaDeCarga', () => {
  it('reconoce los mensajes de cada navegador', () => {
    expect(esFallaDeCarga(new TypeError('Failed to fetch dynamically imported module: https://x/assets/TiendaNubeView-a1.js'))).toBe(true)
    expect(esFallaDeCarga(new TypeError('error loading dynamically imported module: https://x/assets/a.js'))).toBe(true)
    expect(esFallaDeCarga(new TypeError('Importing a module script failed.'))).toBe(true)
    expect(esFallaDeCarga(new Error('Unable to preload CSS for /assets/a.css'))).toBe(true)
  })
  it('no confunde otros errores', () => {
    expect(esFallaDeCarga(new Error('Request failed with status code 500'))).toBe(false)
    expect(esFallaDeCarga(new TypeError("Cannot read properties of undefined (reading 'id')"))).toBe(false)
    expect(esFallaDeCarga(undefined)).toBe(false)
  })
})

describe('alFallarLaCarga', () => {
  it('la primera vez recarga directo en la dirección a la que iba', async () => {
    const { e, recargas } = entorno()
    expect(await alFallarLaCarga('/tienda-nube?x=1', '/stock', e)).toBe('recarga')
    expect(recargas).toEqual(['/tienda-nube?x=1'])
    expect(avisoVersion.visible).toBe(false)
  })

  it('si vuelve a fallar después de recargar, avisa y no recarga de nuevo', async () => {
    const { e, recargas } = entorno()
    await alFallarLaCarga('/tienda-nube', '/stock', e)
    expect(await alFallarLaCarga('/tienda-nube', '/', e)).toBe('aviso')
    expect(await alFallarLaCarga('/pedidos', '/', e)).toBe('aviso')
    expect(recargas).toHaveLength(1)
    expect(avisoVersion).toMatchObject({ visible: true, destino: '/pedidos', pendiente: [] })
  })

  it('después de abrir bien una pantalla, otra versión nueva vuelve a recargar sola', async () => {
    const { e, datos, recargas } = entorno()
    await alFallarLaCarga('/tienda-nube', '/stock', e)
    cargaBien(e)
    expect(datos.has(CLAVE_RECARGA)).toBe(false)
    expect(await alFallarLaCarga('/pedidos', '/tienda-nube', e)).toBe('recarga')
    expect(recargas).toEqual(['/tienda-nube', '/pedidos'])
  })

  it('una marca vieja (de otra vez) no impide recargar', async () => {
    const { e, recargas, pasar } = entorno()
    await alFallarLaCarga('/tienda-nube', '/stock', e)
    pasar(3 * 60_000)
    expect(await alFallarLaCarga('/tienda-nube', '/', e)).toBe('recarga')
    expect(recargas).toHaveLength(2)
  })

  it('sin conexión no recarga: avisa', async () => {
    const { e, recargas } = entorno({ responde: false })
    expect(await alFallarLaCarga('/tienda-nube', '/stock', e)).toBe('aviso')
    expect(recargas).toEqual([])
    expect(avisoVersion).toMatchObject({ visible: true, pendiente: [] })
  })

  it('con trabajo sin guardar no recarga sola y dice qué se perdería', async () => {
    const { e, recargas } = entorno()
    let pendiente: string | null = 'lecturas de la pistola sin enviar o sin confirmar'
    quitar.push(registrarTrabajo(() => pendiente), registrarTrabajo(() => null))
    expect(await alFallarLaCarga('/tienda-nube', '/stock', e)).toBe('aviso')
    expect(recargas).toEqual([])
    expect(avisoVersion.pendiente).toEqual(['lecturas de la pistola sin enviar o sin confirmar'])
    // Terminado el trabajo, la próxima falla ya recarga.
    pendiente = null
    expect(await alFallarLaCarga('/tienda-nube', '/stock', e)).toBe('recarga')
  })

  it('el plano con cambios sin guardar cuenta sólo si se está en el plano', async () => {
    const { e, recargas } = entorno()
    const guardado = new Map([['mororack.deposito.sinGuardar', '1']])
    vi.stubGlobal('localStorage', { getItem: (k: string) => guardado.get(k) ?? null })
    try {
      expect(await alFallarLaCarga('/tienda-nube', '/deposito', e)).toBe('aviso')
      expect(avisoVersion.pendiente).toEqual(['cambios sin guardar en el plano'])
      expect(recargas).toEqual([])
      expect(await alFallarLaCarga('/tienda-nube', '/stock', e)).toBe('recarga')
    } finally { vi.unstubAllGlobals() }
  })

  it('el botón «Recargar» lo pide la persona: borra la marca y va a la dirección', async () => {
    const { e, datos, recargas } = entorno()
    await alFallarLaCarga('/tienda-nube', '/stock', e)
    await alFallarLaCarga('/tienda-nube', '/', e)
    recargarAhora(e)
    expect(datos.has(CLAVE_RECARGA)).toBe(false)
    expect(recargas).toEqual(['/tienda-nube', '/tienda-nube'])
  })
})
