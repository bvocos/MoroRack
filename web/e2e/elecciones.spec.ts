import { expect, test, type Page } from '@playwright/test'
import { sesionDe } from './entorno'
import { apiDe, aviso, avisoCola, cambiarModo, enUbicacion, escanear, esPostMovimientos, guardarPorApi, irAStock, retener, saldo } from './ayudas'

const PELOTAS = '7790000000003'

test.describe('elegir variante', () => {
  test.use({ storageState: sesionDe('armador') })

  test('mientras falta elegir, las lecturas no se toman; lo elegido va con la ubicación de la lectura', async ({ page }) => {
    await irAStock(page, 'guardar')
    await enUbicacion(page, 'P01-E02-N02-C01')
    await escanear(page, 'JO002')
    await expect(aviso(page)).toHaveText('JO002 tiene 3 variantes: elegí cuál.')
    await escanear(page, PELOTAS)
    await expect(avisoCola(page)).toHaveText(`Falta elegir el talle o color de JO002. La lectura «${PELOTAS}» no se tomó: repetila después de elegir.`)
    await page.getByRole('button', { name: 'Talle 42, Blanco' }).click()
    await expect(aviso(page)).toHaveText('Guardaste 1 × JO002 42 Blanco. En P01-E02-N02-C01 quedan 1.')
    const api = await apiDe('armador')
    expect(await saldo(api, 'P01-E02-N02-C01', PELOTAS)).toBe(0)
  })

  test('las lecturas que esperaban en la cola se descartan con aviso', async ({ page }) => {
    await irAStock(page, 'guardar')
    await enUbicacion(page, 'P01-E02-N02-C02')
    const lento = retener(page, u => u.pathname.endsWith('/api/stock/lectura') && u.searchParams.get('codigo') === 'JO002')
    await escanear(page, 'JO002')
    await escanear(page, PELOTAS)
    await escanear(page, PELOTAS)
    lento.soltar()
    await expect(avisoCola(page)).toHaveText(/^Se descartaron las 2 lecturas siguientes.*: volvé a escanearlas\.$/)
    await page.getByRole('button', { name: 'Descartar' }).click()
    await expect(aviso(page)).toHaveText('Descartado: no se registró nada.')
    expect(await saldo(await apiDe('armador'), 'P01-E02-N02-C02', PELOTAS)).toBe(0)
  })
})

test.describe('otro artículo en la gaveta', () => {
  test('el armador no puede mezclar', async ({ browser }) => {
    const api = await apiDe('armador')
    await guardarPorApi(api, 'P01-E02-N03-C01', '7790000102700', 1)
    const page = await (await browser.newContext({ storageState: sesionDe('armador') })).newPage()
    await irAStock(page, 'guardar')
    await enUbicacion(page, 'P01-E02-N03-C01')
    await escanear(page, '7790000102800')
    await expect(aviso(page)).toHaveText('P01-E02-N03-C01 ya tiene otro artículo: va uno solo por gaveta.')
    await expect(page.getByRole('dialog')).toHaveCount(0)
    expect(await saldo(api, 'P01-E02-N03-C01', '7790000102800')).toBe(0)
  })

  test('el encargado guarda igual, y mientras se registra no toma lecturas nuevas', async ({ browser }) => {
    const api = await apiDe('encargado')
    await guardarPorApi(api, 'P01-E02-N03-C02', '7790000102700', 1)
    const page = await (await browser.newContext({ storageState: sesionDe('encargado') })).newPage()
    await irAStock(page, 'guardar')
    await enUbicacion(page, 'P01-E02-N03-C02')
    await escanear(page, '7790000102800')
    const dialogo = page.getByRole('dialog', { name: 'La gaveta ya tiene otro artículo' })
    await expect(dialogo).toContainText('1 × BP1027')

    const lento = retener(page, esPostMovimientos)
    await dialogo.getByRole('button', { name: 'Guardar igual' }).click()
    await expect(dialogo).toBeHidden()
    await escanear(page, PELOTAS)
    await expect(avisoCola(page)).toHaveText(`Se está registrando lo que elegiste. La lectura «${PELOTAS}» no se tomó: repetila.`)
    lento.soltar()
    await expect(aviso(page)).toHaveText('Guardaste 1 × BP1028. En P01-E02-N03-C02 quedan 1.')
    await expect(page.locator('.recientes li').first()).toContainText('con otro artículo en la gaveta')
    expect(await saldo(api, 'P01-E02-N03-C02', PELOTAS)).toBe(0)
  })
})

test.describe('cortes de red', () => {
  test.use({ storageState: sesionDe('armador') })

  /** Lo que llega a la API: el cuerpo de cada POST de movimientos. */
  function cortar(page: Page, como: (intento: number) => 'pasa' | 'guardaYCorta' | 'corta') {
    const cuerpos: unknown[] = []
    let intento = 0
    void page.route(u => esPostMovimientos(u), async (r) => {
      if (r.request().method() !== 'POST') return r.fallback()
      cuerpos.push(r.request().postDataJSON())
      const que = como(++intento)
      if (que === 'pasa') return r.fallback()
      if (que === 'guardaYCorta') await r.fetch()
      await r.abort('internetdisconnected')
    })
    return cuerpos
  }

  test('la API guarda pero la respuesta se pierde: se reintenta solo y se cuenta una vez', async ({ page }) => {
    await irAStock(page, 'guardar')
    await enUbicacion(page, 'P01-E03-N02-C01')
    const cuerpos = cortar(page, i => i === 1 ? 'guardaYCorta' : 'pasa')
    await escanear(page, PELOTAS)
    await expect(aviso(page)).toHaveText('Guardaste 1 × PEL-3. En P01-E03-N02-C01 quedan 1.')
    expect(cuerpos).toHaveLength(2)
    expect(cuerpos[1]).toEqual(cuerpos[0])
    expect(await saldo(await apiDe('armador'), 'P01-E03-N02-C01', PELOTAS)).toBe(1)
  })

  test('sin conexión queda sin confirmar; al cambiar de modo avisa y «Reintentar primero» manda el mismo pedido', async ({ page }) => {
    await irAStock(page, 'guardar')
    await enUbicacion(page, 'P01-E03-N02-C02')
    let sinRed = true
    const cuerpos = cortar(page, i => !sinRed ? 'pasa' : i === 1 ? 'guardaYCorta' : 'corta')
    await escanear(page, PELOTAS)
    await expect(aviso(page)).toHaveText('No hay conexión: no se sabe si quedó registrado 1 × PEL-3 a P01-E03-N02-C02.', { timeout: 20_000 })
    await escanear(page, PELOTAS)
    await expect(avisoCola(page)).toContainText(`Falta elegir si reintentás 1 × PEL-3 a P01-E03-N02-C02, que no se confirmó. La lectura «${PELOTAS}» no se tomó`)

    await cambiarModo(page, 'Retirar')
    const dialogo = page.getByRole('dialog', { name: 'Hay un movimiento sin confirmar' })
    await expect(dialogo).toContainText('1 × PEL-3 a P01-E03-N02-C02')
    sinRed = false
    await dialogo.getByRole('button', { name: 'Reintentar primero' }).click()
    await expect(aviso(page)).toHaveText('Guardaste 1 × PEL-3. En P01-E03-N02-C02 quedan 1.')
    await expect(page.locator('.modos button[aria-pressed="true"]')).toHaveText('Guardar')
    for (const c of cuerpos) expect(c).toEqual(cuerpos[0])
    expect(await saldo(await apiDe('armador'), 'P01-E03-N02-C02', PELOTAS)).toBe(1)
  })

  test('«Descartar y cambiar» deja de lado lo que no se confirmó', async ({ page }) => {
    await irAStock(page, 'guardar')
    await enUbicacion(page, 'P01-E03-N03-C01')
    cortar(page, () => 'corta')
    await escanear(page, PELOTAS)
    await expect(aviso(page)).toContainText('No hay conexión', { timeout: 20_000 })
    await cambiarModo(page, 'Retirar')
    await page.getByRole('dialog', { name: 'Hay un movimiento sin confirmar' }).getByRole('button', { name: 'Descartar y cambiar' }).click()
    await expect(page.locator('.modos button[aria-pressed="true"]')).toHaveText('Retirar')
    await expect(page).toHaveURL(/modo=retirar/)
    await expect(page.getByRole('button', { name: 'Reintentar' })).toHaveCount(0)
    expect(await saldo(await apiDe('armador'), 'P01-E03-N03-C01', PELOTAS)).toBe(0)
  })
})
