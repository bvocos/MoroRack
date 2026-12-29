import { expect, test } from '@playwright/test'
import { baseDePantallas } from './entorno'
import { restaurar } from './planoAislado'

test('la limpieza rechaza otra tanda y revierte el trigger ante errores', async () => {
  const marca = process.env.MORORACK_TANDA
  try {
    process.env.MORORACK_TANDA = 'otra'
    await expect(baseDePantallas().then(db => db.end())).rejects.toThrow('base de esta tanda')
  } finally {
    process.env.MORORACK_TANDA = marca
  }

  const db = await baseDePantallas()
  try {
    const estado = async () => (await db.query(`SELECT tgenabled FROM pg_trigger
      WHERE tgrelid = '"Movimientos"'::regclass AND tgname = 'movimientos_no_se_cambian'`)).rows[0].tgenabled
    await expect(restaurar(db, async () => {
      expect(await estado()).toBe('D')
      await db.query('SELECT 1/0')
    })).rejects.toMatchObject({ code: '22012' })
    expect(await estado()).toBe('O')
  } finally {
    await db.end()
  }
})
