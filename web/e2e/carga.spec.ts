import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import {
  abrirPlano, apiDe, aviso, avisoCola, carga, destino, enUbicacion, escanear, esPostMovimientos, filaDe, frente, guardarPorApi, irAStock, lugarDelFrente,
  retener, saldo, selector, tocarEn3D, vistaDelPlano,
} from './ayudas'
import { LUGARES } from './plano'
import { llega, revisar } from './pedidos'
import { enLaTienda } from './tiendaNubeFalsa'
import { visible } from './nombres'

/**
 * La carga inicial: elegir dónde guardar tocando el 3D (o la lista), y guardar desde la búsqueda o desde «Falta ubicar».
 * El armador puede guardar pero no editar el plano. Los productos son propios (BOLSO-12, MUNEQ-7, VISERA-*, GORRA-S, CUBRE-*).
 */
test.use({ storageState: sesionDe('armador') })

const CUBRE_1 = '7790000120201'
const CUBRE_2 = '7790000120202'

test('sugerencias al escanear producto primero sin registrar movimientos', async ({ page }) => {
  await irAStock(page, 'guardar')
  const movimientos:string[]=[]
  page.on('request',r=>{ if(r.method()==='POST' && r.url().includes('/movimientos')) movimientos.push(r.url()) })
  await escanear(page, CUBRE_1)
  const panel=page.getByLabel('Sugerencias para guardar')
  const primera=panel.getByRole('button',{name:/Recomendada/})
  await expect(primera).toBeVisible()
  const codigo=(await primera.locator('strong').innerText()).split(' · ')[1]!
  await primera.click()
  await expect(destino(page)).toHaveText(codigo)
  expect(movimientos).toEqual([])
})

/** Los muebles de la fila 1 (y = 2), a media altura. */
const P01 = (x: number) => ({ x, y: 2 })

test('elegir en el 3D cada tipo de mueble, un sector y una zona, y guardar varios seguidos', async ({ page }) => {
  const api = await apiDe('armador')
  await irAStock(page, 'guardar')
  await vistaDelPlano(page, '3D')

  // Rack con dos tramos y doble acceso: desde A se ve lo de A y lo compartido; desde B, lo de B.
  await tocarEn3D(page, LUGARES.tramos, 0.9, () => expect(frente(page).locator('h3')).toHaveText('Rack metálico P07-E01', { timeout: 1500 }))
  await expect(frente(page).locator('h4')).toHaveText(['Tramo 1', 'Tramo 2'])
  await expect(lugarDelFrente(page, 'P07-E01-N01-C01')).toContainText('cara A')
  await expect(lugarDelFrente(page, 'P07-E01-B01-C01')).toHaveCount(0)
  await expect(lugarDelFrente(page, 'P07-E01-N02-C01')).toContainText('A y B')
  await frente(page).locator('[data-prueba="lado"]').getByText('Mirando desde B').click()
  await expect(frente(page).locator('h4')).toHaveText(['Tramo 2', 'Tramo 1'])
  await expect(lugarDelFrente(page, 'P07-E01-N01-C01')).toHaveCount(0)
  await lugarDelFrente(page, 'P07-E01-B01-C01').click()
  await expect(destino(page)).toHaveText('P07-E01-B01-C01')
  await expect(page.locator('#s-lectura')).toBeFocused()
  await expect(lugarDelFrente(page, 'P07-E01-B01-C01')).toHaveClass(/elegido/)
  await expect(selector(page).locator('.vista3d')).toHaveAttribute('data-resaltadas', 'P07-E01-B01-C01')

  // El lugar queda elegido: varios productos seguidos, distintos, en el mismo lugar.
  await escanear(page, CUBRE_1)
  await expect(aviso(page)).toHaveText(`Guardaste 1 × ${visible('CUBRE-1')}. En P07-E01-B01-C01 quedan 1.`)
  await escanear(page, CUBRE_1)
  await expect(aviso(page)).toHaveText(`Guardaste 1 × ${visible('CUBRE-1')}. En P07-E01-B01-C01 quedan 2.`)
  await escanear(page, CUBRE_2)
  await expect(aviso(page)).toHaveText(`Guardaste 1 × ${visible('CUBRE-2')}. En P07-E01-B01-C01 quedan 1.`)
  await expect(selector(page).locator('[data-prueba="elegida"]')).toContainText('2 productos · 3')
  await expect(lugarDelFrente(page, 'P07-E01-B01-C01')).toHaveClass(/ocupada/)

  // Modular con nichos irregulares: filas por altura de la base.
  await tocarEn3D(page, LUGARES.nichos, 0.9, () => expect(frente(page).locator('h3')).toHaveText('Mueble modular P07-E02', { timeout: 1500 }))
  await expect(frente(page).locator('.nombre-fila')).toHaveText(['A 120 cm de la base', 'A 60 cm de la base', 'A 0 cm de la base'])
  await expect(frente(page).locator('.fila').nth(1).locator('[data-prueba="lugar"]')).toHaveCount(1)
  await lugarDelFrente(page, 'P07-E02-N02-C01').click()
  await expect(destino(page)).toHaveText('P07-E02-N02-C01')
  await escanear(page, CUBRE_1)
  await expect(aviso(page)).toHaveText(`Guardaste 1 × ${visible('CUBRE-1')}. En P07-E02-N02-C01 quedan 1.`)

  // Modular y cajones comunes.
  await tocarEn3D(page, P01(4), 0.9, () => expect(frente(page).locator('h3')).toHaveText('Mueble modular P01-E02', { timeout: 1500 }))
  await lugarDelFrente(page, 'P01-E02-N01-C03').click()
  await expect(destino(page)).toHaveText('P01-E02-N01-C03')
  await tocarEn3D(page, P01(6.5), 0.9, () => expect(frente(page).locator('h3')).toHaveText('Mueble para cajones P01-E03', { timeout: 1500 }))
  await expect(lugarDelFrente(page, 'P01-E03-N01-C02')).toContainText('Cajón 2')
  // Sólo se elige: P01-E03-N01-C02 es donde la prueba de contenedores lleva el suyo, y un nicho con contenedores no admite stock suelto.
  await lugarDelFrente(page, 'P01-E03-N01-C02').click()
  await expect(destino(page)).toHaveText('P01-E03-N01-C02')

  // Una mesa no guarda nada.
  await tocarEn3D(page, P01(9), 0.9, () => expect(selector(page).locator('.aviso')).toContainText('es una mesa', { timeout: 1500 }))

  // El piso del sector (sin estante exacto) y una zona de piso o pallet.
  await tocarEn3D(page, LUGARES.sector, 0.01, () => expect(destino(page)).toHaveText('SEC-CALZADO', { timeout: 1500 }))
  await escanear(page, CUBRE_1)
  await expect(aviso(page)).toHaveText(/^Guardaste 1 × Cubregrip Elegido Uno · 7790000120201\. En SEC-CALZADO quedan \d+\.$/)
  await tocarEn3D(page, LUGARES.pallet, 0.01, () => expect(destino(page)).toHaveText('PALLET-1', { timeout: 1500 }))
  await escanear(page, CUBRE_2)
  await expect(aviso(page)).toHaveText(/^Guardaste 1 × Cubregrip Elegido Dos · 7790000120202\. En PALLET-1 quedan \d+\.$/)

  expect(await saldo(api, 'P07-E01-B01-C01', CUBRE_1)).toBe(2)
  expect(await saldo(api, 'P07-E01-B01-C01', CUBRE_2)).toBe(1)
  expect(await saldo(api, 'P07-E02-N02-C01', CUBRE_1)).toBe(1)
})

test('la pistola sigue andando con el 3D abierto, y lo tocado no le saca el foco', async ({ page }) => {
  await irAStock(page, 'guardar')
  await vistaDelPlano(page, '3D')
  await tocarEn3D(page, LUGARES.nichos, 0.9, () => expect(frente(page)).toBeVisible({ timeout: 1500 }))
  await expect(page.locator('#s-lectura')).toBeFocused()
  await enUbicacion(page, 'P07-E02-N03-C02')
  await expect(lugarDelFrente(page, 'P07-E02-N03-C02')).toHaveClass(/elegido/)
  await escanear(page, CUBRE_2)
  await expect(aviso(page)).toHaveText(/^Guardaste 1 × Cubregrip Elegido Dos · 7790000120202\. En P07-E02-N03-C02 quedan \d+\.$/)
  await frente(page).locator('[data-prueba="lugar"]').first().click()
  await expect(page.locator('#s-lectura')).toBeFocused()
})

test('sin 3D, la lista de muebles y lugares; también para mover y retirar', async ({ page }) => {
  const api = await apiDe('armador')
  await guardarPorApi(api, 'PALLET-1', CUBRE_1, 2)
  // Como quien eligió la lista antes: el 3D no se baja.
  await page.addInitScript(() => localStorage.setItem('mororack.stock.selector', 'lista'))
  await irAStock(page, 'mover')
  await abrirPlano(page)
  await expect(selector(page).locator('[data-prueba="lista-lugares"]')).toBeVisible()
  await expect(selector(page).locator('canvas')).toHaveCount(0)
  const piso = (codigo: string) => selector(page).locator(`[data-prueba="piso"][data-codigo="${codigo}"]`)
  await piso('PALLET-1').click()
  await expect(page.locator('.lector .lugares .lugar').first().locator('b')).toHaveText('PALLET-1')
  await expect(selector(page).locator('.titulo')).toHaveText('A dónde va')
  await selector(page).locator('[data-prueba="mueble"]', { hasText: 'P07-E02' }).click()
  await lugarDelFrente(page, 'P07-E02-N01-C02').click()
  await expect(destino(page)).toHaveText('P07-E02-N01-C02')
  await escanear(page, CUBRE_1)
  await expect(aviso(page)).toHaveText(/^Moviste 1 × Cubregrip Elegido Uno · 7790000120201\. En P07-E02-N01-C02 quedan \d+\.$/)

  await page.locator('.modos').getByText('Retirar', { exact: true }).click()
  await expect(selector(page).locator('.titulo')).toHaveText('De dónde sacás')
  await piso('PALLET-1').click()
  await expect(destino(page)).toHaveText('PALLET-1')
  await escanear(page, CUBRE_1)
  await expect(aviso(page)).toHaveText(/^Sacaste 1 × Cubregrip Elegido Uno · 7790000120201\. En PALLET-1 quedan \d+\.$/)
})

test('buscar por nombre sin acentos, guardar otra cantidad y avisar si es más de lo que dice Dux', async ({ page }) => {
  await irAStock(page, 'guardar')
  await enUbicacion(page, 'P07-E02-N03-C01')
  await carga(page).getByText('Buscar', { exact: true }).click()
  await carga(page).locator('#c-buscar').fill('munequera nandu')
  const fila = filaDe(page, 'MUNEQ-7')
  await expect(fila).toContainText('Muñequera Ñandú')
  await expect(fila).toContainText('Dux: 7')
  await expect(fila).toContainText('Falta: 7')
  await fila.getByRole('button', { name: 'Otra cantidad' }).click()
  await fila.getByLabel('Cantidad a guardar').fill('3')
  await fila.getByRole('button', { name: 'Guardar', exact: true }).click()
  await expect(aviso(page)).toHaveText(`Guardaste 3 × ${visible('MUNEQ-7')}. En P07-E02-N03-C01 quedan 3.`)
  await expect(fila).toContainText('Falta: 4')

  await fila.getByRole('button', { name: 'Otra cantidad' }).click()
  await fila.getByLabel('Cantidad a guardar').fill('6')
  await fila.getByRole('button', { name: 'Guardar', exact: true }).click()
  await expect(aviso(page)).toContainText('Ojo: ya hay 2 más de lo que dice Dux (7).')
  await expect(fila).toContainText('Sobrante: 2')
  expect(await saldo(await apiDe('armador'), 'P07-E02-N03-C01', '7790000120007')).toBe(9)
})

test('«Falta ubicar» con «Guardar 12»: espera el lugar si todavía no se eligió, y no toma lecturas mientras registra', async ({ page }) => {
  await irAStock(page, 'guardar')
  const avance = carga(page).locator('[data-prueba="avance"]')
  await expect(avance).toBeVisible()
  const porUbicarAntes = await avance.locator('div').nth(2).locator('dd').textContent()
  await carga(page).locator('#c-filtro').fill('bolso carga')
  const fila = filaDe(page, 'BOLSO-12')
  await fila.getByRole('button', { name: 'Guardar 12' }).click()
  await expect(page.locator('[data-prueba="espera-lugar"]')).toContainText(`12 × ${visible('BOLSO-12')}`)
  await expect(page.locator('#s-lectura')).toBeFocused()

  await vistaDelPlano(page, 'Lista')
  const lento = retener(page, esPostMovimientos)
  await selector(page).locator('[data-prueba="piso"][data-codigo="PALLET-1"]').click()
  await escanear(page, CUBRE_2)
  await expect(avisoCola(page)).toHaveText(`Se está registrando lo que elegiste. La lectura «${CUBRE_2}» no se tomó: repetila.`)
  lento.soltar()
  await expect(aviso(page)).toHaveText(/^Guardaste 12 × Bolso Carga Inicial · 7790000120012\. En PALLET-1 quedan \d+\.$/)
  await expect(page.locator('[data-prueba="espera-lugar"]')).toHaveCount(0)
  await expect(fila).toHaveCount(0)
  await expect(avance.locator('div').nth(2).locator('dd')).not.toHaveText(porUbicarAntes!)
  expect(await saldo(await apiDe('armador'), 'PALLET-1', '7790000120012')).toBe(12)
})

test('si lo que falta cambia mientras tanto (otra persona, un pedido), no guarda de más y pone al día lo que falta', async ({ page }) => {
  await irAStock(page, 'guardar')
  await enUbicacion(page, 'P07-E02-N01-C01')
  await carga(page).locator('#c-filtro').fill('cubregrip elegido dos')
  // Que ya sea la lista filtrada (la primera, sin filtro, también lo puede mostrar).
  await expect(carga(page).locator('[data-prueba="fila"]')).toHaveCount(1)
  const fila = filaDe(page, 'CUBRE-2')
  const boton = fila.getByRole('button', { name: /^Guardar \d+$/ })
  const antes = Number((await boton.textContent())!.replace(/\D/g, ''))
  await guardarPorApi(await apiDe('armador2'), 'PALLET-1', CUBRE_2, 1)
  await boton.click()
  // No se sabe por qué cambió: el aviso no le echa la culpa a nadie.
  await expect(aviso(page)).toHaveText(`Cambió lo que falta ubicar de CUBRE-2: ahora son ${antes - 1}, no ${antes}. No se guardó nada.`)
  await expect(fila.getByRole('button', { name: `Guardar ${antes - 1}` })).toBeVisible()
  expect(await saldo(await apiDe('armador'), 'P07-E02-N01-C01', CUBRE_2)).toBe(0)

  // Una venta pagada que sigue en el depósito: Dux no cambió, pero ahora falta ubicar 2 más.
  const pedido = { id: 910301, numero: 301, productos: [{ sku: 'CUBRE-2', nombre: 'Cubregrip Elegido Dos', cantidad: 2 }] }
  await llega(pedido)
  try {
    await fila.getByRole('button', { name: `Guardar ${antes - 1}` }).click()
    await expect(aviso(page)).toHaveText(`Cambió lo que falta ubicar de CUBRE-2: ahora son ${antes + 1}, no ${antes - 1}. No se guardó nada.`)
    await expect(fila.getByRole('button', { name: `Guardar ${antes + 1}` })).toBeVisible()
    expect(await saldo(await apiDe('armador'), 'P07-E02-N01-C01', CUBRE_2)).toBe(0)
  } finally {
    // Cancelado deja de contar como pagado sin retirar (y sale de la lista de pedidos).
    await enLaTienda({ ...pedido, estado: 'cancelled' })
    await revisar()
  }
})

test('marcar varios como Local: se revisan antes, también los que no están a la vista, y se ven «según Dux»', async ({ page }) => {
  await irAStock(page, 'guardar')
  const filas = carga(page).locator('[data-prueba="fila"]')
  // Se eligen con filtros distintos: al cambiar el filtro, los anteriores siguen elegidos sin verse.
  for (const [filtro, sku] of [['visera del local roja', 'VISERA-R'], ['visera del local azul', 'VISERA-A'], ['gorra para sacar', 'GORRA-S']]) {
    await carga(page).locator('#c-filtro').fill(filtro)
    await expect(filas).toHaveCount(1)
    await filaDe(page, sku).getByRole('checkbox').check()
  }
  await expect(carga(page).locator('[data-prueba="elegidos-resumen"]')).toHaveText('3 elegidos, 2 no están a la vista. Antes de marcar, se revisan todos.')
  await carga(page).locator('[data-prueba="revisar-elegidos"]').click()
  const revision = carga(page).locator('[data-prueba="revision"]')
  await expect(revision.locator('h3')).toHaveText('Revisá los elegidos: 3 productos')
  // El armador no tiene «stock.configurar»: sólo puede marcar Local.
  await expect(revision.locator('[data-prueba="confirmar-no-se-guarda"]')).toHaveCount(0)
  await expect(carga(page).locator('[data-prueba="sugerir"]')).toHaveCount(0)
  const elegido = (sku: string) => revision.locator(`[data-prueba="elegido"][data-codigo="${sku}"]`)
  await expect(elegido('VISERA-R')).toContainText('(no está a la vista)')
  await expect(elegido('VISERA-A')).toContainText('(no está a la vista)')
  await expect(elegido('GORRA-S')).not.toContainText('no está a la vista')
  // Se saca uno: no se marca, y sigue en lo que falta ubicar sin elegir.
  await revision.getByRole('button', { name: `Sacar ${visible('GORRA-S')}` }).click()
  await expect(revision.locator('[data-prueba="elegido"]')).toHaveCount(2)
  await revision.locator('[data-prueba="confirmar-local"]').click()
  await expect(carga(page).getByRole('status')).toHaveText('Quedaron marcados 2 productos como Local.')
  await expect(revision).toHaveCount(0)
  await expect(filaDe(page, 'GORRA-S').getByRole('checkbox')).not.toBeChecked()
  await expect(carga(page).locator('[data-prueba="revisar-elegidos"]')).toHaveCount(0)
  await carga(page).locator('#c-filtro').fill('visera del local')
  await expect(filas).toHaveCount(0)

  await carga(page).getByText('Buscar', { exact: true }).click()
  await carga(page).locator('#c-buscar').fill('visera del local roja')
  await expect(filaDe(page, 'VISERA-R')).toContainText('Local: 4 (según Dux)')

  await irAStock(page, 'consultar')
  await escanear(page, '7790000120101')
  await expect(page.locator('.consulta [data-prueba="local"]')).toHaveText('Local: 4 (según Dux)')
  await expect(page.getByLabel(/Está en el local/)).toBeChecked()
})

test('quien guarda ve el plano para elegir, pero no lo puede editar', async ({ page }) => {
  await irAStock(page, 'guardar')
  await abrirPlano(page)
  await expect(selector(page).locator('[data-prueba="abrir-plano"]')).toBeVisible()
  const r = await page.request.put('/api/deposito', { data: {} })
  expect(r.status()).toBe(403)
})
