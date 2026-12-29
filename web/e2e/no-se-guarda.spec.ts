import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { apiDe, carga, filaDe, guardarPorApi, idArticulo, irAStock } from './ayudas'

/**
 * «No se guarda en el depósito» de a varios, desde la carga inicial: se sugieren por el nombre, los confirma una persona con
 * «stock.configurar», lo ubicado y lo Local no se cambian (con el motivo), y en «Marcados» se ven y se desmarcan.
 * Productos propios: ENV-MOTO, FLETE-INT, SERV-LOC.
 */
test.use({ storageState: sesionDe('encargado') })

const FLETE = '7790000120502'

test('marcar «no se guarda» de a varios: sugeridos, revisión, motivos, marcados y desmarcar', async ({ page }) => {
  const api = await apiDe('encargado')
  // El flete tiene algo ubicado y el servicio está marcado Local: ninguno de los dos se cambia.
  await guardarPorApi(api, 'PALLET-1', FLETE, 1)
  const local = await api.put('/api/stock/articulos/local', { data: { ids: [await idArticulo(api, '7790000120503')], enLocal: true } })
  expect(local.ok(), await local.text()).toBe(true)

  await irAStock(page, 'guardar')
  const lista = carga(page)
  await lista.locator('[data-prueba="sugerir"]').click()
  const sugeridos = lista.locator('[data-prueba="sugeridos"]')
  await expect(sugeridos.locator('[data-prueba="sugerido"][data-codigo="ENV-MOTO"]')).toBeVisible()
  await expect(sugeridos.locator('[data-prueba="sugerido"][data-codigo="FLETE-INT"]')).toBeVisible()
  // Lo Local no se sugiere; y sugerir no marca nada.
  await expect(sugeridos.locator('[data-prueba="sugerido"][data-codigo="SERV-LOC"]')).toHaveCount(0)
  await sugeridos.locator('[data-prueba="elegir-sugeridos"]').click()

  // En la revisión quedan sólo los propios: el resto de los sugeridos se saca.
  const revision = lista.locator('[data-prueba="revision"]')
  const elegidos = revision.locator('[data-prueba="elegido"]')
  await expect(elegidos.first()).toBeVisible()
  for (const codigo of await elegidos.evaluateAll(es => es.map(e => e.getAttribute('data-codigo')!)))
    if (!['ENV-MOTO', 'FLETE-INT'].includes(codigo)) await revision.getByRole('button', { name: `Sacar ${codigo}` }).click()
  await expect(elegidos).toHaveCount(2)
  await revision.locator('[data-prueba="confirmar-no-se-guarda"]').click()
  await expect(lista.getByRole('status')).toHaveText('Quedó marcado 1 producto como «no se guarda en el depósito».')
  await expect(lista.locator('[data-prueba="omitidos"] li[data-codigo="FLETE-INT"]')).toContainText('Tiene 1 ubicado en el depósito: retiralo antes.')

  // Salió de lo que falta ubicar; el flete sigue.
  await lista.locator('#c-filtro').fill('moto express')
  await expect(lista.locator('[data-prueba="fila"]')).toHaveCount(0)
  await lista.locator('#c-filtro').fill('flete al interior')
  await expect(filaDe(page, 'FLETE-INT')).toBeVisible()

  // «Marcados»: se ven los de cada marca y se desmarcan.
  await lista.getByText('Marcados', { exact: true }).click()
  await lista.locator('[data-prueba="que-marca"]').getByText('No se guarda', { exact: true }).click()
  await lista.locator('#c-filtro').fill('moto express')
  await expect(filaDe(page, 'ENV-MOTO')).toContainText('No se guarda en el depósito')
  await filaDe(page, 'ENV-MOTO').getByRole('checkbox').check()
  await lista.locator('[data-prueba="quitar-marca"]').click()
  await expect(lista.getByRole('status')).toHaveText('Se quitó la marca «no se guarda en el depósito» a 1 producto.')
  await expect(lista.locator('[data-prueba="fila"]')).toHaveCount(0)

  await lista.locator('[data-prueba="que-marca"]').getByText('Local', { exact: true }).click()
  await lista.locator('#c-filtro').fill('encordado del local')
  await expect(filaDe(page, 'SERV-LOC')).toContainText('Local:')
  await filaDe(page, 'SERV-LOC').getByRole('checkbox').check()
  await lista.locator('[data-prueba="quitar-marca"]').click()
  await expect(lista.getByRole('status')).toHaveText('Se quitó la marca Local a 1 producto.')

  // Los dos vuelven a lo que falta ubicar.
  await lista.getByText('Falta ubicar', { exact: true }).click()
  await lista.locator('#c-filtro').fill('moto express')
  await expect(filaDe(page, 'ENV-MOTO')).toBeVisible()
  await lista.locator('#c-filtro').fill('encordado del local')
  await expect(filaDe(page, 'SERV-LOC')).toBeVisible()

  // Queda en la auditoría.
  const auditoria = await (await apiDe('admin')).get('/api/auditoria', { params: { buscar: 'ENV-MOTO' } })
  expect(auditoria.ok()).toBe(true)
  // Se busca por el código de Dux, aunque la auditoría muestre el nombre.
  expect(await auditoria.text()).toContain('Envío en Moto Express')
})
