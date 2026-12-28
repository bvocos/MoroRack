import { expect, test } from '@playwright/test'
import { passwordDe, sesionDe, type Perfil } from './entorno'

const menu = (page: import('@playwright/test').Page) => page.locator('nav[aria-label="Principal"] a')

test('entra con su contraseña, no con otra, y sale', async ({ page }) => {
  await page.goto('/ingresar')
  await page.fill('#usuario', 'armador')
  await page.fill('#password', 'no-es-la-contraseña')
  await page.getByRole('button', { name: 'Ingresar' }).click()
  await expect(page.locator('.p-message-error')).toBeVisible()
  await expect(page).toHaveURL(/\/ingresar/)

  await page.fill('#password', passwordDe('armador'))
  await page.getByRole('button', { name: 'Ingresar' }).click()
  await expect(menu(page)).toHaveText(['Inicio', 'Productos', 'Pedidos', 'Stock', 'Local', 'Depósito'])
  await page.getByRole('button', { name: 'Salir' }).click()
  await expect(page).toHaveURL(/\/ingresar/)
  await page.goto('/stock')
  await expect(page).toHaveURL(/\/ingresar/)
})

/** Qué ve cada perfil en el menú y en Stock. */
const casos: { perfil: Perfil; ve: string[]; noVe: string[]; modos: string[] }[] = [
  { perfil: 'admin', ve: ['Inicio', 'Productos', 'Stock', 'Depósito', 'Dux', 'Usuarios', 'Auditoría'], noVe: [], modos: ['Guardar', 'Mover', 'Retirar', 'Consultar'] },
  { perfil: 'encargado', ve: ['Inicio', 'Productos', 'Stock', 'Depósito'], noVe: ['Dux', 'Usuarios', 'Auditoría'], modos: ['Guardar', 'Mover', 'Retirar', 'Consultar'] },
  { perfil: 'recepcion', ve: ['Inicio', 'Productos', 'Stock', 'Depósito'], noVe: ['Dux', 'Usuarios', 'Auditoría'], modos: ['Guardar', 'Mover', 'Retirar', 'Consultar'] },
  { perfil: 'armador', ve: ['Inicio', 'Productos', 'Stock', 'Depósito'], noVe: ['Dux', 'Usuarios', 'Auditoría'], modos: ['Guardar', 'Mover', 'Retirar', 'Consultar'] },
  { perfil: 'embalador', ve: ['Inicio', 'Productos', 'Stock', 'Depósito'], noVe: ['Dux', 'Usuarios', 'Auditoría'], modos: ['Consultar'] },
  { perfil: 'consulta', ve: ['Inicio', 'Productos', 'Stock', 'Depósito'], noVe: ['Dux', 'Usuarios', 'Auditoría'], modos: ['Consultar'] },
]

for (const c of casos) {
  test.describe(`perfil ${c.perfil}`, () => {
    test.use({ storageState: sesionDe(c.perfil) })

    test('ve sólo lo que le permite su perfil', async ({ page }) => {
      await page.goto('/stock')
      for (const v of c.ve) await expect(menu(page).getByText(v, { exact: true })).toBeVisible()
      for (const v of c.noVe) await expect(menu(page).getByText(v, { exact: true })).toHaveCount(0)
      await expect(page.locator('.modos button')).toHaveText(c.modos)
      if (c.perfil !== 'admin') {
        await page.goto('/usuarios')
        await expect(page).not.toHaveURL(/\/usuarios/)
      }
    })
  })
}

test.describe('configurar un artículo', () => {
  test('el encargado puede fijar la ubicación; el armador no ve esa parte', async ({ browser }) => {
    for (const [perfil, puede] of [['encargado', true], ['armador', false]] as const) {
      const contexto = await browser.newContext({ storageState: sesionDe(perfil) })
      const page = await contexto.newPage()
      await page.goto('/stock?modo=consultar')
      await page.locator('#s-lectura').pressSequentially('7790000102700')
      await page.locator('#s-lectura').press('Enter')
      await expect(page.locator('.consulta h2')).toHaveText('Paleta Bullpadel talle 1')
      await expect(page.locator('#s-fija')).toHaveCount(puede ? 1 : 0)
      await contexto.close()
    }
  })
})
