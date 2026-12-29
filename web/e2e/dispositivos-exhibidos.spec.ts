import { readFile } from 'node:fs/promises'
import { expect, test, type Page } from '@playwright/test'
import { sesionDe } from './entorno'
import { apiDe, guardarPorApi, idArticulo, saldo } from './ayudas'
import { visible } from './nombres'

test.use({ storageState: sesionDe('armador') })

/**
 * «Nunca se exhibieron», en las tres pantallas. Cada pantalla tiene sus productos del Dux falso, que no usa ninguna otra
 * prueba: EXH{n} en dos talles y EXH{n}-SOLO. Guarda en la zona PISO-LOCAL, que es sólo de estas pruebas.
 */
const PANTALLA: Record<string, number> = { computadora: 1, tablet: 2, celular: 3 }
const ZONA = 'PISO-LOCAL'

const sinDesborde = async (page: Page) =>
  expect(await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)).toBeLessThanOrEqual(0)

test('los que nunca se exhibieron: agrupados por código, con el detalle por variante, exportar y pasar al local', async ({ page }, info) => {
  const n = PANTALLA[info.project.name] ?? 1
  const api = await apiDe('encargado')
  const talleS = `77900001600${n}1`
  await guardarPorApi(api, ZONA, talleS, 2)

  await page.goto('/local')
  await page.locator('[data-prueba="ir-nunca-exhibidos"]').click()
  await expect(page.locator('h1')).toHaveText('Nunca se exhibieron')
  await expect(page.locator('[data-prueba="registro-desde"]')).toContainText('Hay registro desde el')
  await page.locator('[data-prueba="buscar-exhibidos"]').fill(`EXH${n}`)
  const modelos = page.locator('[data-prueba="modelo"]')
  await expect(modelos).toHaveCount(2)
  const modelo = modelos.and(page.locator(`[data-codigo="EXH${n}"]`))
  // Un solo renglón por código: el stock de los dos talles y dónde está.
  await expect(modelo).toContainText('Stock: 7')
  await expect(modelo).toContainText(`${ZONA} (2)`)

  // Exportar: una fila por variante.
  const [descarga] = await Promise.all([page.waitForEvent('download'), page.locator('[data-prueba="exportar-exhibidos"]').click()])
  const csv = await readFile((await descarga.path())!, 'utf8')
  expect(csv).toContain(`"S";"Negro";"77900001600${n}1"`)
  expect(csv).toContain(`"M";"Negro";"77900001600${n}2"`)
  expect(csv).not.toContain(`"EXH${n}"`)
  expect(csv).toContain(`"77900001600${n}3"`)

  // El detalle por variante.
  await modelo.locator('[data-prueba="ver-variantes"]').click()
  const variantes = modelo.locator('[data-prueba="variante"]')
  await expect(variantes).toHaveCount(2)
  await sinDesborde(page)
  await info.attach('nunca-exhibidos', { body: await page.screenshot({ fullPage: true }), contentType: 'image/png' })

  // Pasar al local un talle desde su ubicación: el modelo entero deja de figurar.
  const s = variantes.and(page.locator(`[data-id="${await idArticulo(api, talleS)}"]`))
  await s.locator('[data-prueba="pasar-local"]').click()
  const dialogo = page.getByRole('dialog', { name: 'Pasar al local' })
  await expect(dialogo.locator('#pase-lugar')).toContainText(ZONA)
  await dialogo.locator('#pase-cantidad').fill('1')
  await dialogo.locator('[data-prueba="confirmar-pase"]').click()
  await expect(page.locator('[data-prueba="aviso-exhibidos"]')).toContainText(`Pasaste 1 × ${visible(`EXH${n}`, { talle: 'S' })} de ${ZONA} al local.`)
  await expect(modelos).toHaveCount(1)
  await expect(modelos.first()).toHaveAttribute('data-codigo', `EXH${n}-SOLO`)
  expect(await saldo(api, ZONA, talleS)).toBe(1)

  // Deshacer ese pase desde Stock: vuelve la unidad, se quita la marca que puso y no cuenta como exhibido.
  await page.goto('/stock')
  const ultimo = page.locator('.recientes').filter({ hasText: 'Lo último que hiciste' }).locator('li').first()
  await expect(ultimo).toContainText(visible(`EXH${n}`, { talle: 'S' }))
  await ultimo.getByRole('button', { name: 'Deshacer' }).click()
  await expect(page.locator('.aviso[role="status"]')).toContainText('También se quitó la marca «en el local».')
  expect(await saldo(api, ZONA, talleS)).toBe(2)
  await info.attach('deshacer-pase', { body: await page.screenshot({ fullPage: true }), contentType: 'image/png' })
  await page.goto('/local/nunca-exhibidos')
  await page.locator('[data-prueba="buscar-exhibidos"]').fill(`EXH${n}`)
  await expect(modelos).toHaveCount(2)

  // Se vuelve a pasar, ahora sí.
  await modelo.locator('[data-prueba="ver-variantes"]').click()
  await s.locator('[data-prueba="pasar-local"]').click()
  await dialogo.locator('#pase-cantidad').fill('1')
  await dialogo.locator('[data-prueba="confirmar-pase"]').click()
  await expect(page.locator('[data-prueba="aviso-exhibidos"]')).toContainText(`Pasaste 1 × ${visible(`EXH${n}`, { talle: 'S' })} de ${ZONA} al local.`)
  await expect(modelos).toHaveCount(1)
  expect(await saldo(api, ZONA, talleS)).toBe(1)

  // Sin ubicación, sólo se marca.
  await modelos.first().locator('[data-prueba="ver-variantes"]').click()
  await modelos.first().locator('[data-prueba="pasar-local"]').click()
  await expect(dialogo).toContainText('No está ubicado en el depósito: sólo se marca.')
  await dialogo.locator('[data-prueba="confirmar-pase"]').click()
  await expect(page.locator('[data-prueba="aviso-exhibidos"]')).toContainText('quedó marcado en el local')
  await expect(modelos).toHaveCount(0)

  // Aunque después se quite la marca, siguen contando como exhibidos.
  const ids = [await idArticulo(api, talleS), await idArticulo(api, `77900001600${n}3`)]
  expect((await api.put('/api/stock/articulos/local', { data: { ids, enLocal: false } })).ok()).toBe(true)
  await page.reload()
  await page.locator('[data-prueba="buscar-exhibidos"]').fill(`EXH${n}`)
  await expect(page.locator('[data-prueba="total-exhibidos"]')).toHaveText('0 modelos')
  await sinDesborde(page)
})
