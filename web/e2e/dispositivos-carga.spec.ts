import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { abrirPlano, apiDe, aviso, carga, destino, escanear, filaDe, frente, irAStock, lugarDelFrente, saldo, selector, tocarEn3D, vistaDelPlano } from './ayudas'
import { LUGARES } from './plano'
import { visible } from './nombres'

/**
 * La carga inicial en computadora, tablet y celular: elegir tocando el 3D y guardar desde la lista. Cada pantalla guarda su
 * propia variante de TOALLA (el color dice cuál), en un lugar del modular con nichos.
 */
test.use({ storageState: sesionDe('armador') })

const BARRAS: Record<string, string> = { computadora: '7790000120301', tablet: '7790000120302', celular: '7790000120303' }
const LUGAR: Record<string, string> = { computadora: 'P07-E02-N01-C01', tablet: 'P07-E02-N01-C02', celular: 'P07-E02-N03-C01' }

test('elegir en el 3D y guardar desde «Falta ubicar», sin que la pantalla se desborde', async ({ page }, info) => {
  const pantalla = info.project.name
  await irAStock(page, 'guardar')
  // En el celular el plano arranca cerrado, para no bajar el 3D si no hace falta.
  const boton = selector(page).locator('[data-prueba="abrir-plano"]')
  await expect(boton).toHaveAttribute('aria-expanded', pantalla === 'celular' ? 'false' : 'true')
  await abrirPlano(page)
  await vistaDelPlano(page, '3D')

  await tocarEn3D(page, LUGARES.nichos, 0.9, () => expect(frente(page)).toBeVisible({ timeout: 1500 }))
  await lugarDelFrente(page, LUGAR[pantalla]!).click()
  await expect(destino(page)).toHaveText(LUGAR[pantalla]!)

  await escanear(page, BARRAS[pantalla]!)
  await expect(aviso(page)).toContainText(`Guardaste 1 × ${visible('TOALLA', { color: pantalla })}.`)

  await carga(page).locator('#c-filtro').fill(`toalla ${pantalla}`)
  const fila = filaDe(page, 'TOALLA')
  await fila.getByRole('button', { name: 'Guardar 4' }).click()
  await expect(aviso(page)).toContainText(`Guardaste 4 × ${visible('TOALLA', { color: pantalla })}. En ${LUGAR[pantalla]} quedan`)
  await expect(fila).toHaveCount(0)
  expect(await saldo(await apiDe('armador'), LUGAR[pantalla]!, BARRAS[pantalla]!)).toBe(5)

  const ancho = await page.evaluate(() => ({ documento: document.documentElement.scrollWidth, ventana: window.innerWidth }))
  expect(ancho.documento).toBeLessThanOrEqual(ancho.ventana)
})
