import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { aviso, cambiarModo, enUbicacion, escanear, irAStock } from './ayudas'
import { visible } from './nombres'

test.use({ storageState: sesionDe('recepcion') })

/** Un nivel de P01-E05 por tamaño de pantalla: así las tres corridas no se pisan. */
const NIVEL: Record<string, string> = { computadora: 'N01', tablet: 'N02', celular: 'N03' }

test('guardar y consultar entra en la pantalla, con lecturas muy seguidas', async ({ page }, info) => {
  const codigo = `P01-E05-${NIVEL[info.project.name] ?? 'N01'}`
  await irAStock(page, 'guardar')
  await enUbicacion(page, codigo)
  for (let i = 0; i < 5; i++) await escanear(page, '7790000000003')
  await expect(aviso(page)).toHaveText(`Guardaste 1 × ${visible('PEL-3')}. En ${codigo} quedan 5.`)
  await info.attach('guardar', { body: await page.screenshot(), contentType: 'image/png' })

  await cambiarModo(page, 'Consultar')
  await escanear(page, codigo)
  await expect(page.locator('.consulta .lista li')).toHaveText([/Pelotas x3.*5$/s])
  const desborde = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)
  expect(desborde).toBeLessThanOrEqual(0)
  await info.attach('consultar', { body: await page.screenshot({ fullPage: true }), contentType: 'image/png' })
})
