import { expect, test } from '@playwright/test'
import { sesionDe } from './entorno'
import { frente, irAStock, lugarDelFrente, selector, tocarEn3D } from './ayudas'

/**
 * El selector con un depósito grande: 100 racks de 5 niveles × 4 espacios (2.000 ubicaciones). El plano compartido de las
 * pruebas no se toca: la respuesta de /stock/plano y /stock/lugares se arma acá. Mide cuánto tarda en verse el 3D, cuánto
 * tarda cada cuadro y cuánto entre tocar un mueble y ver su frente, y que la pistola no espere al 3D. Los tiempos quedan
 * como anotaciones de la prueba (se ven en el informe y en la salida).
 */
test.use({ storageState: sesionDe('armador') })

const RACKS = 100, NIVELES = 5, ESPACIOS = 4
const dos = (n: number) => String(n).padStart(2, '0')
const racks = Array.from({ length: RACKS }, (_, i) => ({
  id: `00000000-0000-0000-0000-${String(100000000000 + i)}`, pasillo: Math.floor(i / 10) + 1, numero: (i % 10) + 1,
  x: 2 + (i % 10) * 2.5, y: 2 + Math.floor(i / 10) * 3, rotacion: 0, ancho: 1.7, alto: 2, profundidad: 0.6, niveles: NIVELES,
  posicionesPorNivel: ESPACIOS, sectorId: null, mueble: null,
}))
const codigo = (r: typeof racks[number], n: number, p: number) => `P${dos(r.pasillo)}-E${dos(r.numero)}-N${dos(n)}-C${dos(p)}`
const ubicaciones = racks.flatMap(r => Array.from({ length: NIVELES * ESPACIOS }, (_, k) => {
  const n = Math.floor(k / ESPACIOS) + 1, p = (k % ESPACIOS) + 1
  return { id: `${r.id}-${n}-${p}`, codigo: codigo(r, n, p), estanteriaId: r.id, zonaId: null, sectorId: null, nivel: n, posicion: p, caraB: false, ocupada: (n + p) % 3 === 0 }
}))
const documento = {
  plano: { nombre: 'Depósito grande', ancho: 30, largo: 32, alto: 4, croquisEscala: 0.02, croquisX: 0, croquisY: 0, croquisOpacidad: 0.5 },
  sectores: [], estanterias: racks, zonas: [],
}

test('el selector con 2.000 ubicaciones: se ve, dibuja y abre el frente sin frenar la pistola', async ({ page }, info) => {
  expect(ubicaciones).toHaveLength(2_000)
  await page.route(u => u.pathname.endsWith('/api/stock/plano'), r => r.fulfill({ json: { documento, ubicaciones } }))
  await page.route(u => u.pathname.endsWith('/api/stock/lugares'), r => {
    const id = new URL(r.request().url()).searchParams.get('estanteriaId')
    return r.fulfill({ json: ubicaciones.filter(u => u.estanteriaId === id).map(u => ({
      ubicacion: { id: u.id, codigo: u.codigo, tipo: 'rack', descripcion: '', activa: true, estanteriaId: u.estanteriaId, zonaId: null },
      nivel: u.nivel, posicion: u.posicion, caraB: false, cara: null, contenido: [],
    })) })
  })
  const anotar = (tipo: string, ms: number) => {
    info.annotations.push({ type: tipo, description: `${ms.toFixed(1)} ms` })
    console.log(`${tipo}: ${ms.toFixed(1)} ms`)
  }

  const inicio = Date.now()
  await irAStock(page, 'guardar')
  anotar('pantalla lista para la pistola', Date.now() - inicio)
  await expect(selector(page).locator('canvas')).toBeVisible()
  await expect.poll(() => page.evaluate(() => (window as unknown as { __vista3d?: { dibujos: number } }).__vista3d?.dibujos ?? 0)).toBeGreaterThan(0)
  anotar('3D visible (desde que se abre la pantalla)', Date.now() - inicio)
  const m = await page.evaluate(() => (window as unknown as { __vista3d: { armado: number; ultimoDibujo: number } }).__vista3d)
  anotar('armado de la escena', m.armado)
  anotar('un cuadro', m.ultimoDibujo)

  // Mientras el 3D está abierto, la pistola escribe en su campo.
  await expect(page.locator('#s-lectura')).toBeFocused()

  const rack = racks[44]!
  let tocado = 0
  await tocarEn3D(page, rack, 1, async () => {
    tocado = Date.now()
    await expect(frente(page).locator('h3')).toContainText(`P${dos(rack.pasillo)}-E${dos(rack.numero)}`, { timeout: 1500 })
  })
  anotar('tocar un mueble → ver su frente', Date.now() - tocado)
  await expect(lugarDelFrente(page, codigo(rack, 5, 4))).toBeVisible()
  expect(m.ultimoDibujo).toBeLessThan(100)
})
