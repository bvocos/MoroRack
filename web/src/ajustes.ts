export type ModoAjustes = 'Simulacion' | 'Prueba' | 'Activo'
export type EstadoAjuste = 'Pendiente' | 'Descartado' | 'ContarDeNuevo' | 'Enviando' | 'SinConfirmar' | 'Verificado' | 'Revisar' | 'Rechazado' | 'Simulado' | 'CargadoAMano'

export interface AjusteDux {
  id: string
  estado: EstadoAjuste
  articuloId: string
  nombre: string
  talle: string | null
  color: string | null
  /** Sólo para la exportación a Dux (es donde se empareja con Dux): no se muestra. */
  codItem: string
  dux: number | null
  pendiente: number
  contado: number
  deposito: number
  local: number | null
  diferencia: number
  tipo: 'INGRESO' | 'EGRESO'
  cantidad: number
  grande: boolean
  contadoPor: string
  contadoEn: string
  vencido: boolean
  motivo: string | null
  codExterno: string
}

export const MODOS: Record<ModoAjustes, { nombre: string; descripcion: string }> = {
  Simulacion: { nombre: 'Simulación', descripcion: 'No se manda nada a Dux: se ve lo que se mandaría.' },
  Prueba: { nombre: 'Prueba', descripcion: 'Se manda uno solo, de un producto y una unidad.' },
  Activo: { nombre: 'Activo', descripcion: 'Cada ajuste aprobado se carga en Dux.' },
}

export const ESTADOS_AJUSTE: Record<EstadoAjuste, { texto: string; tipo: 'success' | 'info' | 'warn' | 'danger' | 'secondary' }> = {
  Pendiente: { texto: 'Pendiente', tipo: 'info' },
  Descartado: { texto: 'Descartado', tipo: 'secondary' },
  ContarDeNuevo: { texto: 'Contar de nuevo', tipo: 'warn' },
  Enviando: { texto: 'Mandándose', tipo: 'warn' },
  SinConfirmar: { texto: 'Sin confirmar', tipo: 'danger' },
  Verificado: { texto: 'En Dux', tipo: 'success' },
  Revisar: { texto: 'Revisar en Dux', tipo: 'danger' },
  Rechazado: { texto: 'Rechazado por Dux', tipo: 'danger' },
  Simulado: { texto: 'Simulado', tipo: 'secondary' },
  CargadoAMano: { texto: 'Cargado a mano', tipo: 'success' },
}

/**
 * Una fila para cargar a mano en Dux. La documentación de la API no describe el Excel de importación de Dux: las columnas
 * son las que pide el POST (código, variante por talle y color, tipo y cantidad) y hay que confirmarlas contra la plantilla
 * de Dux antes de usarlo.
 */
export function filaExcel(a: AjusteDux): (string | number | null)[] {
  return [a.codItem, a.nombre, a.talle, a.color, a.tipo, a.cantidad, a.codExterno]
}
export const ENCABEZADO_EXCEL = ['Código', 'Producto', 'Talle', 'Color', 'Tipo', 'Cantidad', 'Código externo']

function celda(v: string | number | null) {
  if (typeof v === 'number') return String(v).replace('.', ',')
  const texto = v ?? ''
  return '"' + (/^\s*[=+@-]/.test(texto) ? "'" : '') + texto.replaceAll('"', '""') + '"'
}

export function csv(filas: (string | number | null)[][]): string {
  return [ENCABEZADO_EXCEL, ...filas].map(f => f.map(celda).join(';')).join('\r\n')
}

export function descargarCsv(nombre: string, filas: (string | number | null)[][]) {
  const enlace = document.createElement('a')
  enlace.href = URL.createObjectURL(new Blob(['\uFEFF' + csv(filas)], { type: 'text/csv;charset=utf-8' }))
  enlace.download = nombre
  enlace.click()
  URL.revokeObjectURL(enlace.href)
}
