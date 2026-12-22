export interface Sincronizacion {
  id: number
  inicio: string
  fin: string | null
  estado: 'EnCurso' | 'Exitosa' | 'Fallida'
  origen: string
  leidos: number
  nuevos: number
  cambiados: number
  dadosDeBaja: number
  error: string | null
  pideConfirmacion: boolean
}

export interface EstadoDux {
  configurada: boolean
  deposito: string | null
  automatica: boolean
  enCurso: boolean
  ultimaExitosa: string | null
  ultima: Sincronizacion | null
  articulos: number
  conStock: number
  conStockSinCodigoBarra: number
}

/** «recién», «hace 12 min», «hace 3 h», «hace 2 días». */
export function hace(fecha: string, ahora = Date.now()): string {
  const minutos = Math.floor((ahora - new Date(fecha).getTime()) / 60000)
  if (minutos < 1) return 'recién'
  if (minutos < 60) return `hace ${minutos} min`
  const horas = Math.floor(minutos / 60)
  if (horas < 24) return `hace ${horas} h`
  const dias = Math.floor(horas / 24)
  return `hace ${dias} ${dias === 1 ? 'día' : 'días'}`
}

const numero = new Intl.NumberFormat('es-AR', { maximumFractionDigits: 2 })
export const cantidad = (n: number) => numero.format(n)

export function resumen(s: Sincronizacion): string {
  if (s.estado === 'EnCurso') return 'Leyendo Dux…'
  if (s.estado === 'Fallida') return s.error ?? 'Falló.'
  const partes = [[s.nuevos, 'nuevos'], [s.cambiados, 'con cambios'], [s.dadosDeBaja, 'dados de baja']] as const
  const cambios = partes.filter(([n]) => n > 0).map(([n, texto]) => `${cantidad(n)} ${texto}`)
  return `${cantidad(s.leidos)} artículos leídos: ${cambios.join(', ') || 'sin cambios'}.`
}
