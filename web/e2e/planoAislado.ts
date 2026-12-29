import { test as base } from '@playwright/test'
import { baseDePantallas, verificarTanda } from './entorno'

export async function restaurar(db: Awaited<ReturnType<typeof baseDePantallas>>, aplicar: () => Promise<void>) {
  await verificarTanda(db)
  await db.query('BEGIN')
  try {
    await db.query('ALTER TABLE "Movimientos" DISABLE TRIGGER movimientos_no_se_cambian')
    await aplicar()
    await db.query('ALTER TABLE "Movimientos" ENABLE TRIGGER movimientos_no_se_cambian')
    await db.query('COMMIT')
  } catch (error) {
    // PostgreSQL revierte el ALTER incluso si la transacción quedó abortada.
    await db.query('ROLLBACK')
    throw error
  }
}

// La API usa conexiones propias. Un rollback en la conexión del test no deshace sus PUT.
// Guardar las filas originales en tablas temporales de esta sesión. Restaurarlas incluso
// si falla una aserción o se agota el tiempo, sin dejar contenedores ni movimientos nuevos.
const tablas = ['Planos', 'Sectores', 'Zonas', 'Estanterias', 'Ubicaciones', 'Contenedores',
  'MedidasArticulos', 'Movimientos', 'RegistrosAuditoria'] as const

export const test = base.extend<{ aislarPlano: void }>({
  aislarPlano: [async ({}, use, info) => {
    if (info.config.workers !== 1) throw new Error('El plano compartido requiere un solo worker.')
    const db = await baseDePantallas()
    try {
      for (const tabla of tablas) {
        await db.query(`CREATE TEMP TABLE "antes_${tabla}" AS TABLE "${tabla}"`)
      }
      try {
        await use()
      } finally {
        await restaurar(db, async () => {
          // Primero las filas nuevas que dependen de otras, después los datos originales.
          for (const tabla of [...tablas].reverse()) {
            await db.query(`DELETE FROM "${tabla}" t WHERE NOT EXISTS
              (SELECT FROM "antes_${tabla}" a WHERE a."Id" = t."Id")`)
          }
          for (const tabla of tablas) {
            const { fields } = await db.query(`SELECT * FROM "antes_${tabla}" LIMIT 0`)
            const columnas = fields.filter(f => f.name !== 'Id').map(f => db.escapeIdentifier(f.name))
            const cambios = columnas.map(c => `${c} = EXCLUDED.${c}`).join(', ')
            await db.query(`INSERT INTO "${tabla}" AS t SELECT * FROM "antes_${tabla}"
              ON CONFLICT ("Id") DO UPDATE SET ${cambios}
              WHERE to_jsonb(t) IS DISTINCT FROM to_jsonb(EXCLUDED)`)
          }
        })
      }
    } finally {
      await db.end()
    }
  }, { auto: true }],
})
