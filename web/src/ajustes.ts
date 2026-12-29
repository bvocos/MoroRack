export type ModoAjustes = 'Simulacion' | 'Prueba' | 'Activo'
export type EstadoAjuste = 'Pendiente' | 'Descartado' | 'ContarDeNuevo' | 'Enviando' | 'SinConfirmar' | 'Verificado' | 'Revisar' | 'Rechazado' | 'Simulado'

export interface AjusteDux {
  id: string
  estado: EstadoAjuste
  articuloId: string
  nombre: string
  talle: string | null
  color: string | null
  codItem: string
  dux: number | null
  pendiente: number
  contado: number
  deposito: number
  local: number | null
  /** Vendidas por Mercado Libre o en el local que todavía no salieron (se restan). */
  vendidasSinSalir: number
  /** «Puede haber ventas sin despachar», si el conteo da más que Dux. */
  aviso: string | null
  /** Quedó tomado y pasó el plazo: se puede retomar buscando antes en Dux. */
  trabado: boolean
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
}


const cantidad = (n: number) => n.toLocaleString('es-AR', { maximumFractionDigits: 3 })

/** La cuenta de la diferencia, como se muestra al aprobar: contado − vendidas sin salir − (Dux + pagado sin retirar). */
export function cuentaDiferencia(a: Pick<AjusteDux, 'contado' | 'vendidasSinSalir' | 'dux' | 'pendiente' | 'diferencia'>): string {
  const vendidas = a.vendidasSinSalir ? ` − ${cantidad(a.vendidasSinSalir)} vendidas sin salir` : ''
  const pendiente = a.pendiente ? ` + ${cantidad(a.pendiente)} pagado sin retirar` : ''
  const signo = a.diferencia > 0 ? '+' : ''
  return `${cantidad(a.contado)} contadas${vendidas} − (Dux ${a.dux === null ? 's/d' : cantidad(a.dux)}${pendiente}) = ${signo}${cantidad(a.diferencia)}`
}
