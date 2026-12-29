import { randomUUID } from 'node:crypto'
import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
import { PUERTO_DUX, sesionDe } from './entorno'
import { apiDe, escanear, guardarPorApi, idArticulo, irAStock } from './ayudas'
import { revisar } from './pedidos'

/**
 * «Contar todo» y los ajustes de stock en Dux, siempre contra el Dux falso. Productos propios (AJU-*), guardados en PALLET-1.
 * En Simulación no sale ningún POST; en Activo se manda la diferencia una sola vez (doble clic, dos administradores, 503
 * que igual se registró); una venta o un ajuste manual en Dux entre el conteo y la aprobación piden contar de nuevo, y una
 * venta mientras se cuenta pide revisar lo contado. Se aprueba después de revisar Tienda Nube. Al final vuelve a Simulación.
 */
test.describe.configure({ mode: 'serial' })

const LUGAR = 'PALLET-1'
const BARRAS = { m: '7790000190101', l: '7790000190102', local: '7790000190103', err: '7790000190104', e503: '7790000190105' }
const DUX = `http://localhost:${PUERTO_DUX}/__dux`

async function controlDux(cambio: Record<string, unknown> = {}): Promise<number> {
  const r = await fetch(DUX, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(cambio) })
  return (await r.json()).posts
}

/** Cuenta por la API (como la pantalla): todo en PALLET-1 y, si va, en el local. */
async function contarPorApi(api: APIRequestContext, barras: string, cantidad: number, local?: number) {
  const articuloId = await idArticulo(api, barras)
  const vista = await (await api.get(`/api/stock/contar-todo/${articuloId}`)).json()
  const lugar = (await (await api.get(`/api/stock/lectura?codigo=${LUGAR}`)).json()).ubicacion.id
  const r = await api.post('/api/stock/contar-todo', { data: {
    articuloId, revision: vista.revision, idLectura: randomUUID(), ubicaciones: [{ ubicacionId: lugar, cantidad }], local: local ?? null, completo: true,
    stockDuxVisto: vista.stockDux } })
  expect(r.ok(), await r.text()).toBe(true)
  return (await r.json()).ajuste as { id: string; diferencia: number }
}

const fila = (page: Page, id: string) => page.locator(`[data-prueba="ajuste"][data-id="${id}"]`)

/** Aprueba después de una revisión de Tienda Nube (sin una posterior al conteo no se aprueba). */
async function aprobarEnPantalla(page: Page, id: string) {
  await revisar()
  await page.goto('/dux')
  await fila(page, id).getByRole('checkbox').check()
  await page.locator('[data-prueba="aprobar"]').click()
}

test('contar todo con talles y local: ajusta el estante, deja el ajuste pendiente y en Simulación no manda nada', async ({ browser }, info) => {
  const encargado = await apiDe('encargado')
  const admin = await apiDe('admin')
  await guardarPorApi(encargado, LUGAR, BARRAS.m, 3)
  await guardarPorApi(encargado, LUGAR, BARRAS.local, 2)
  expect((await admin.put('/api/stock/articulos/local', { data: { ids: [await idArticulo(admin, BARRAS.local)], enLocal: true } })).ok()).toBe(true)
  const postsAntes = await controlDux()

  const contexto = await browser.newContext({ storageState: sesionDe('encargado') })
  const page = await contexto.newPage()
  await irAStock(page, 'consultar')

  // Talle M: Dux 4, había 3 en el estante y hay 5. El estante se corrige con un «Ajuste» y la diferencia con Dux es +1.
  await escanear(page, BARRAS.m)
  await expect(page.locator('.consulta header')).toContainText('Remera para Ajustar')
  await page.locator('[data-prueba="contar-todo-abrir"]').click()
  const dialogo = page.locator('[data-prueba="contar-todo"]')
  await expect(dialogo.locator('[data-prueba="dux-espera"]')).toHaveText('4')
  await dialogo.getByLabel(`Contado en ${LUGAR}`).fill('5')
  await expect(dialogo.locator('[data-prueba="total-contado"]')).toHaveText('5')
  // Sin «esto es todo lo que hay» no se registra.
  await expect(dialogo.locator('[data-prueba="registrar-conteo"]')).toBeDisabled()
  await dialogo.locator('[data-prueba="es-todo"]').check()
  await info.attach('contar-todo', { body: await page.screenshot(), contentType: 'image/png' })
  // Mientras se contaba, se vendió uno en Dux: al confirmar avisa, muestra lo nuevo y pide confirmar de nuevo.
  await controlDux({ stock: { cod: 'AJU-REM', det: 1901, delta: -1 } })
  await dialogo.locator('[data-prueba="registrar-conteo"]').click()
  await expect(dialogo.locator('[data-prueba="dux-cambio"]')).toContainText('Dux pasó de 4 a 3')
  await expect(dialogo.locator('[data-prueba="dux-espera"]')).toHaveText('3')
  await expect(dialogo.locator('[data-prueba="registrar-conteo"]')).toBeDisabled()
  await info.attach('dux-cambio-al-contar', { body: await page.screenshot(), contentType: 'image/png' })
  await dialogo.locator('[data-prueba="es-todo"]').check()
  await dialogo.locator('[data-prueba="registrar-conteo"]').click()
  await expect(dialogo.locator('[data-prueba="ajustados"]')).toContainText(`${LUGAR}: tenía 3, quedó en 5`)
  await expect(dialogo.locator('[data-prueba="ajuste-pendiente"]')).toContainText('+2')
  await info.attach('contar-todo-resultado', { body: await page.screenshot(), contentType: 'image/png' })
  await dialogo.getByRole('button', { name: 'Listo' }).click()

  // Del local: pide también cuántos hay en el local, y las vendidas que todavía no salieron. 2 + 5 en el local − 1 vendida − Dux 5 = +1.
  await escanear(page, BARRAS.local)
  await expect(page.locator('.consulta header')).toContainText('Gorra para Ajustar del Local')
  await page.locator('[data-prueba="contar-todo-abrir"]').click()
  await expect(dialogo).toContainText('Gorra para Ajustar del Local')
  await dialogo.getByLabel(`Contado en ${LUGAR}`).fill('2')
  await dialogo.locator('[data-prueba="es-todo"]').check()
  await expect(dialogo.locator('[data-prueba="registrar-conteo"]')).toBeDisabled()
  await dialogo.getByLabel('Contado en el local').fill('5')
  await expect(dialogo.locator('[data-prueba="vendidas-sin-salir"]')).toHaveValue('0')
  await dialogo.locator('[data-prueba="vendidas-sin-salir"]').fill('8')
  await expect(dialogo.locator('[data-prueba="registrar-conteo"]')).toBeDisabled()
  await dialogo.locator('[data-prueba="vendidas-sin-salir"]').fill('1')
  await info.attach('contar-todo-vendidas', { body: await page.screenshot(), contentType: 'image/png' })
  await dialogo.locator('[data-prueba="registrar-conteo"]').click()
  await expect(dialogo.locator('[data-prueba="resultado-conteo"]')).toContainText('2 en el depósito y 5 en el local, menos 1 vendidas sin salir')
  await expect(dialogo.locator('[data-prueba="ajuste-pendiente"]')).toContainText('+1')
  await dialogo.getByRole('button', { name: 'Listo' }).click()
  await contexto.close()

  // El Administrador los ve y los aprueba en Simulación: no sale ningún POST.
  const pa = await (await browser.newContext({ storageState: sesionDe('admin') })).newPage()
  await revisar()
  await pa.goto('/dux')
  const lista = pa.locator('[data-prueba="lista-ajustes"]')
  await expect(lista).toContainText('Remera para Ajustar')
  const gorra = lista.locator('[data-prueba="ajuste"]', { hasText: 'Gorra para Ajustar del Local' })
  await expect(gorra.locator('[data-prueba="vendidas"]')).toContainText('1 vendidas sin salir')
  await expect(gorra.locator('[data-prueba="aviso-ventas"]')).toContainText('Puede haber ventas sin despachar')
  await expect(pa.locator('[data-prueba="revision-tienda-nube"]')).not.toContainText('nunca')
  await expect(pa.locator('[data-modo="Simulacion"]')).toHaveAttribute('aria-checked', 'true')
  await info.attach('ajustes-pendientes', { body: await pa.screenshot({ fullPage: true }), contentType: 'image/png' })
  for (const nombre of ['Remera para Ajustar', 'Gorra para Ajustar del Local'])
    await lista.locator('[data-prueba="ajuste"]', { hasText: nombre }).getByRole('checkbox').check()
  await pa.locator('[data-prueba="aprobar"]').click()
  await expect(pa.locator('[data-prueba="aviso-ajustes"]')).toContainText('Simulación: no se mandó nada. Se habría mandado un INGRESO de 2')
  await expect(pa.locator('[data-prueba="aviso-ajustes"]')).toContainText('Se habría mandado un INGRESO de 1')
  await info.attach('simulacion', { body: await pa.screenshot({ fullPage: true }), contentType: 'image/png' })
  expect(await controlDux()).toBe(postsAntes)
})

test('en Activo: venta en el medio, doble clic, dos administradores, 503 que igual se registró, 403 y 409', async ({ browser }, info) => {
  const encargado = await apiDe('encargado')
  const admin = await apiDe('admin')
  const r = await admin.put('/api/dux/ajustes/configuracion', { data: { idSucursal: 1, sucursal: 'Casa central', idPersonal: 7, personal: 'Bruno Depósito' } })
  expect(r.ok(), await r.text()).toBe(true)

  // Pasar a Activo pide confirmación.
  const pa = await (await browser.newContext({ storageState: sesionDe('admin') })).newPage()
  await pa.goto('/dux')
  await pa.locator('[data-modo="Activo"]').click()
  await info.attach('confirmar-activo', { body: await pa.screenshot(), contentType: 'image/png' })
  await pa.locator('[data-prueba="confirmar-modo"]').click()
  await expect(pa.locator('[data-modo="Activo"]')).toHaveAttribute('aria-checked', 'true')

  try {
    // Talle L: Dux 6, se cuentan 8. Se vende uno en Dux antes de aprobar: hay que contar de nuevo, y no sale nada.
    await guardarPorApi(encargado, LUGAR, BARRAS.l, 8)
    const primero = await contarPorApi(encargado, BARRAS.l, 8)
    expect(primero.diferencia).toBe(2)
    await controlDux({ stock: { cod: 'AJU-REM', det: 1902, delta: -1 } })
    let posts = await controlDux()
    await aprobarEnPantalla(pa, primero.id)
    await expect(fila(pa, primero.id).locator('[data-prueba="estado"]')).toHaveText('Contar de nuevo')
    await expect(fila(pa, primero.id)).toContainText('El stock de Dux cambió desde el conteo (de 6 a 5)')
    expect(await controlDux()).toBe(posts)

    // Se cuenta de nuevo (8 − 5 = +3) y se aprueba con doble clic: un solo POST, con id_det_item, y Dux queda en 8.
    const segundo = await contarPorApi(encargado, BARRAS.l, 8)
    expect(segundo.diferencia).toBe(3)
    await revisar()
    await pa.goto('/dux')
    await fila(pa, segundo.id).getByRole('checkbox').check()
    await pa.locator('[data-prueba="aprobar"]').dblclick()
    await expect(pa.locator('[data-prueba="aviso-ajustes"]')).toContainText('Dux quedó en 8')
    expect(await controlDux()).toBe(posts + 1)
    const movimientos = (await (await fetch(DUX)).json()).movimientos as { items: { cod: string; det: number | null; tipo: string; cantidad: number }[] }[]
    expect(movimientos.at(-1)!.items).toEqual([{ cod: 'AJU-REM', det: 1902, tipo: 'INGRESO', cantidad: 3 }])
    await info.attach('activo-verificado', { body: await pa.screenshot({ fullPage: true }), contentType: 'image/png' })

    // Dos administradores aprueban el mismo a la vez: se manda una sola vez.
    posts = await controlDux()
    const tercero = await contarPorApi(encargado, BARRAS.l, 9)
    await revisar()
    const pb = await (await browser.newContext({ storageState: sesionDe('admin') })).newPage()
    await Promise.all([pa.goto('/dux'), pb.goto('/dux')])
    await fila(pa, tercero.id).getByRole('checkbox').check()
    await fila(pb, tercero.id).getByRole('checkbox').check()
    await Promise.all([pa.locator('[data-prueba="aprobar"]').click(), pb.locator('[data-prueba="aprobar"]').click()])
    // Uno lo manda y verifica; el otro no lo toma (está mandándose o ya verificado).
    const avisos = [pa.locator('[data-prueba="aviso-ajustes"]'), pb.locator('[data-prueba="aviso-ajustes"]')]
    for (const a of avisos) await expect(a).toContainText(/Dux quedó en 9|No se tomó/)
    expect((await Promise.all(avisos.map(a => a.textContent()))).filter(t => t?.includes('Dux quedó en 9'))).toHaveLength(1)
    await info.attach('dos-administradores', { body: await pb.screenshot({ fullPage: true }), contentType: 'image/png' })
    await Promise.all([pa.reload(), pb.reload()])
    await expect(fila(pa, tercero.id)).toHaveCount(0)
    await expect(fila(pb, tercero.id)).toHaveCount(0)
    expect(await controlDux()).toBe(posts + 1)

    // 503 que igual quedó registrado: se busca por su código y no se manda otra vez.
    // Dos ajustes manuales en Dux después del conteo que se compensan: el stock no cambia, pero hay que contar de nuevo.
    await guardarPorApi(encargado, LUGAR, BARRAS.e503, 3)
    const conManual = await contarPorApi(encargado, BARRAS.e503, 3)
    await controlDux({ ajusteManual: { cod: 'AJU-503', det: null, variacion: -1 } })
    await controlDux({ ajusteManual: { cod: 'AJU-503', det: null, variacion: 1 } })
    await aprobarEnPantalla(pa, conManual.id)
    await expect(fila(pa, conManual.id).locator('[data-prueba="estado"]')).toHaveText('Contar de nuevo')
    await expect(fila(pa, conManual.id)).toContainText('un ajuste de stock')

    const conCorte = await contarPorApi(encargado, BARRAS.e503, 3)
    posts = await controlDux({ registrarY503: 1 })
    await aprobarEnPantalla(pa, conCorte.id)
    await expect(pa.locator('[data-prueba="aviso-ajustes"]')).toContainText('Dux quedó en 3')
    expect(await controlDux()).toBe(posts + 1)

    // 403: falta el permiso «Ingresos/egresos de stock»; queda rechazado y se explica qué hacer.
    await guardarPorApi(encargado, LUGAR, BARRAS.err, 4)
    const sinPermiso = await contarPorApi(encargado, BARRAS.err, 4)
    await controlDux({ sinPermiso: true })
    await aprobarEnPantalla(pa, sinPermiso.id)
    await expect(pa.locator('[data-prueba="aviso-ajustes"]')).toContainText('falta el permiso «Ingresos/egresos de stock»')
    await expect(fila(pa, sinPermiso.id).locator('[data-prueba="estado"]')).toHaveText('Rechazado por Dux')
    await info.attach('dux-403', { body: await pa.screenshot({ fullPage: true }), contentType: 'image/png' })
    await controlDux({ sinPermiso: false })

    // 409: stock insuficiente en Dux; se explica y queda rechazado, para revisar y contar de nuevo.
    await controlDux({ sinStock: true })
    await aprobarEnPantalla(pa, sinPermiso.id)
    await expect(pa.locator('[data-prueba="aviso-ajustes"]')).toContainText('stock insuficiente')
    await info.attach('dux-409', { body: await pa.screenshot({ fullPage: true }), contentType: 'image/png' })
  } finally {
    await controlDux({ sinPermiso: false, sinStock: false, registrarY503: 0 })
    const r2 = await admin.put('/api/dux/ajustes/configuracion', { data: { modo: 'Simulacion', confirmar: true } })
    expect(r2.ok(), await r2.text()).toBe(true)
  }
})
