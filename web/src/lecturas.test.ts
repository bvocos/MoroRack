import { afterEach, describe, expect, it, vi } from 'vitest'
import { ColaDeLecturas, conReintentos, nuevoIdLectura, type ResultadoLectura } from './stock'

/** Una cola con un procesador falso: cada código devuelve lo indicado y deja (o no) una elección pendiente. */
function armar(resultados: Record<string, ResultadoLectura>, demora = 0) {
  const procesadas: string[] = []
  const avisos: string[] = []
  let pendiente: string | null = null
  const cola = new ColaDeLecturas(async (t) => {
    await new Promise(r => setTimeout(r, demora))
    procesadas.push(t)
    const r = resultados[t] ?? 'bien'
    if (r === 'eleccion') pendiente = `el talle o color de ${t}`
    return r
  }, () => pendiente, (a) => avisos.push(a))
  return { cola, procesadas, avisos, elegir: () => { pendiente = null } }
}

describe('cola de lecturas', () => {
  it('las lecturas rápidas se procesan todas y en orden', async () => {
    const { cola, procesadas } = armar({}, 5)
    await Promise.all(['A', 'B', 'C'].map(t => cola.leer(t)))
    expect(procesadas).toEqual(['A', 'B', 'C'])
  })

  it('con una variante por elegir, la lectura siguiente no se toma y se avisa; JO002 queda esperando', async () => {
    const { cola, procesadas, avisos, elegir } = armar({ JO002: 'eleccion' })
    await cola.leer('JO002')
    await cola.leer('7790000010201')
    expect(procesadas).toEqual(['JO002'])
    expect(avisos).toEqual(['Falta elegir el talle o color de JO002. La lectura «7790000010201» no se tomó: repetila después de elegir.'])
    // Elegida la variante, la lectura repetida entra.
    elegir()
    await cola.leer('7790000010201')
    expect(procesadas).toEqual(['JO002', '7790000010201'])
  })

  it('lo que ya esperaba detrás de una elección se descarta con aviso, no en silencio', async () => {
    const { cola, procesadas, avisos } = armar({ JO002: 'eleccion' }, 5)
    await Promise.all(['JO002', 'X1', 'X2'].map(t => cola.leer(t)))
    expect(procesadas).toEqual(['JO002'])
    expect(avisos).toEqual(['Se descartaron las 2 lecturas siguientes porque falta elegir: volvé a escanearlas.'])
  })

  it('si una lectura sale mal, la siguiente se descarta y se dice cuál', async () => {
    const { cola, procesadas, avisos } = armar({ MALA: 'mal' }, 5)
    await Promise.all(['MALA', 'OTRA'].map(t => cola.leer(t)))
    expect(procesadas).toEqual(['MALA'])
    expect(avisos).toEqual(['Se descartó la lectura siguiente («OTRA»): volvé a escanearla.'])
  })
})

describe('elecciones por la cola', () => {
  it('mientras se registra lo elegido, una lectura nueva no entra y se avisa', async () => {
    const { cola, procesadas, avisos } = armar({})
    let terminar!: () => void
    const eleccion = cola.elegir(() => new Promise<ResultadoLectura>(listo => { terminar = () => listo('bien') }))
    expect(cola.ocupada).toBe(true)
    await cola.leer('7790000010202')
    expect(procesadas).toEqual([])
    expect(avisos).toEqual(['Se está registrando lo que elegiste. La lectura «7790000010202» no se tomó: repetila.'])
    terminar()
    expect(await eleccion).toBe('bien')
    await cola.leer('7790000010202')
    expect(procesadas).toEqual(['7790000010202'])
  })

  it('no se registran dos elecciones a la vez', async () => {
    const { cola } = armar({})
    let terminar!: () => void
    const primera = cola.elegir(() => new Promise<ResultadoLectura>(listo => { terminar = () => listo('bien') }))
    let segunda = false
    expect(await cola.elegir(async () => { segunda = true; return 'bien' })).toBe('mal')
    expect(segunda).toBe(false)
    terminar()
    await primera
  })
})

describe('reintentos ante un corte', () => {
  const deRed = (e: unknown) => (e as { red?: boolean }).red === true
  const sinEsperar = async () => {}

  it('repite el mismo pedido (con el mismo identificador) hasta que llega la respuesta', async () => {
    const id = nuevoIdLectura()
    const enviados: string[] = []
    let veces = 0
    const r = await conReintentos(async () => {
      enviados.push(id)
      if (++veces < 3) throw { red: true }
      return 'listo'
    }, deRed, [1, 1, 1], sinEsperar)
    expect(r).toBe('listo')
    expect(enviados).toEqual([id, id, id])
  })

  it('un error con respuesta (409) no se repite', async () => {
    let veces = 0
    await expect(conReintentos(async () => { veces++; throw { red: false } }, deRed, [1, 1], sinEsperar)).rejects.toEqual({ red: false })
    expect(veces).toBe(1)
  })

  it('después de los reintentos, el error de red llega a la pantalla', async () => {
    let veces = 0
    await expect(conReintentos(async () => { veces++; throw { red: true } }, deRed, [1, 1], sinEsperar)).rejects.toEqual({ red: true })
    expect(veces).toBe(3)
  })
})

describe('identificador de lectura', () => {
  afterEach(() => vi.unstubAllGlobals())
  const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/

  it('es un UUID distinto cada vez', () => {
    const a = nuevoIdLectura(), b = nuevoIdLectura()
    expect(a).toMatch(uuid)
    expect(a).not.toBe(b)
  })

  it('funciona también sin randomUUID (red local por http)', () => {
    const real = globalThis.crypto
    vi.stubGlobal('crypto', { getRandomValues: (b: Uint8Array) => real.getRandomValues(b) })
    expect(nuevoIdLectura()).toMatch(uuid)
  })
})
