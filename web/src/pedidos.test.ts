import { describe, expect, it } from 'vitest'
import { accion, accionesLocal, antiguedad, paradasDelPedido, hace, textoEnvioTienda, ultimaRevision, motivoSinPedidos, sobraDelDeposito, textoEntrega, marcas, recorrido, ubicacionesPendientes, type DetallePedido, type FilaPedido, type LineaDetalle } from './pedidos'

const fila = (cambios: Partial<FilaPedido> = {}): FilaPedido => ({
  id: '1', numero: 100, comprador: 'Ana', pagadoEn: null, creadoEnTienda: '2026-12-01T10:00:00Z', retiro: false, estado: 'PorPreparar',
  cancelado: false, salioSinRegistrar: false, armandoPor: null, hayQueDevolver: false, productos: 1, porResolver: 0, ...cambios,
})

const linea = (cambios: Partial<LineaDetalle> = {}): LineaDetalle => ({
  id: 'l', sku: 'A', nombre: 'A', variante: null, cantidad: 1, vigente: true, estado: 'Emparejada', como: 'Codigo', motivo: null, controlado: 0,
  idVariante: null, requerido: 1, retirado: 0, falta: 1, sobra: 0, articulo: null, ubicaciones: [], ...cambios,
})

const detalle = (cambios: Partial<DetallePedido> = {}): DetallePedido => ({
  id: '1', numero: 100, comprador: null, creadoEnTienda: '2026-12-01T10:00:00Z', pagadoEn: null, retiro: false, estado: 'PorPreparar', cancelado: false,
  salioSinRegistrar: false, estadoTienda: 'open', pagoTienda: 'paid', envioTienda: 'unpacked', armandoPor: null, tomadoPorMi: false, armadoPor: null,
  armadoEn: null, armadoPorMi: false, controladoPor: null, controladoEn: null, controloQuienArmo: false, despachadoPor: null, despachadoEn: null,
  hayQueDevolver: false, completo: false, lineas: [], ...cambios,
})

describe('antigüedad', () => {
  const ahora = new Date('2026-12-01T12:30:00Z').getTime()
  it('cuenta desde el pago y, si no hay, desde la creación', () => {
    expect(antiguedad({ pagadoEn: '2026-12-01T12:00:00Z', creadoEnTienda: '2026-11-01T00:00:00Z' }, ahora)).toBe('30 min')
    expect(antiguedad({ pagadoEn: null, creadoEnTienda: '2026-12-01T09:00:00Z' }, ahora)).toBe('3 h')
    expect(antiguedad({ pagadoEn: '2026-11-30T12:00:00Z', creadoEnTienda: '' }, ahora)).toBe('1 día')
    expect(antiguedad({ pagadoEn: '2026-11-28T12:00:00Z', creadoEnTienda: '' }, ahora)).toBe('3 días')
  })
  it('un reloj adelantado no da números negativos', () => {
    expect(antiguedad({ pagadoEn: '2026-12-01T13:00:00Z', creadoEnTienda: '' }, ahora)).toBe('0 min')
  })
})

describe('marcas', () => {
  it('muestra primero lo urgente', () => {
    const m = marcas(fila({ cancelado: true, hayQueDevolver: true, porResolver: 2, armandoPor: 'Juan', estado: 'Armando' }))
    expect(m.map(x => x.texto)).toEqual(['Cancelado', 'Hay que devolver', '2 productos por resolver', 'Lo arma Juan'])
  })
  it('sin nada raro no hay marcas', () => expect(marcas(fila())).toEqual([]))
})

describe('acción', () => {
  const todo = () => true
  const nada = () => false
  it('sigue el estado', () => {
    expect(accion(detalle(), todo)).toBe('tomar')
    expect(accion(detalle({ estado: 'Armando', tomadoPorMi: true }), todo)).toBe('armar')
    expect(accion(detalle({ estado: 'Armado' }), todo)).toBe('controlar')
    expect(accion(detalle({ estado: 'Controlado' }), todo)).toBe('despachar')
    expect(accion(detalle({ estado: 'Despachado' }), todo)).toBe('nada')
  })
  it('sin permiso no hay acción, y un cancelado no se toca', () => {
    expect(accion(detalle(), nada)).toBe('nada')
    expect(accion(detalle({ cancelado: true }), todo)).toBe('nada')
  })
  it('el que salió sin registrar pide de dónde salió', () => {
    expect(accion(detalle({ salioSinRegistrar: true, estado: 'PorPreparar' }), todo)).toBe('registrarSalida')
  })
  it('«nada para preparar» lo cierra quien empareja; el armador no lo toma', () => {
    expect(accion(detalle({ nadaParaPreparar: true }), todo)).toBe('cerrar')
    expect(accion(detalle({ nadaParaPreparar: true }), p => p === 'pedidos.armar')).toBe('nada')
  })
})

it('sugiere vecinos por coordenadas y deja al final lo que no tiene posición',()=>{
  const parada=(id:string,x:number|null,y:number|null,reservado=1)=>({
    ubicacion:{id,codigo:id,tipo:'rack' as const,descripcion:'',activa:true,unArticulo:true,estanteriaId:null,zonaId:null},
    x,y,reservado,cantidad:1,
  })
  const orden=recorrido([
    detalle({id:'a',lineas:[linea({ubicaciones:[parada('sin plano',null,null),parada('A',0,4)]})]}),
    detalle({id:'b',lineas:[linea({ubicaciones:[parada('B',3,0),parada('C',5,0),parada('sin reserva',1,1,0)]})]})
  ])
  expect(orden.map(o=>o.ubicacion.id)).toEqual(['B','C','A','sin plano'])
})

describe('ubicaciones para el 3D', () => {
  it('sólo las de lo que falta sacar, sin repetir y ordenadas', () => {
    const u = (codigo: string) => ({ ubicacion: { id: codigo, codigo, tipo: 'rack' as const, descripcion: '', activa: true, estanteriaId: null, zonaId: null }, cantidad: 1 })
    const p = detalle({ lineas: [
      linea({ id: 'a', ubicaciones: [u('P01-E02'), u('P01-E01')] }),
      linea({ id: 'b', falta: 0, ubicaciones: [u('P02-E01')] }),
      linea({ id: 'c', ubicaciones: [u('P01-E01')] }),
    ] })
    expect(ubicacionesPendientes(p)).toEqual(['P01-E01', 'P01-E02'])
  })
})

describe('forma de entrega y lista vacía', () => {
  it('siempre con el nombre de la forma de entrega', () => {
    expect(textoEntrega({ retiro: true, formaEntrega: 'Empire Padel' })).toBe('Retira en el local · Empire Padel')
    expect(textoEntrega({ retiro: false, formaEntrega: 'Punto de retiro' })).toBe('Envío · Punto de retiro')
    expect(textoEntrega({ retiro: false, formaEntrega: null })).toBe('Envío')
  })
  it('dice por qué no hay pedidos; el error, sólo si viene', () => {
    const lectura = (estado: 'sinConectar' | 'sinActivar' | 'sinRevisar' | 'conError' | 'alDia', error: string | null = null) => ({ estado, ultimaExitosa: null, error })
    expect(motivoSinPedidos(lectura('sinConectar'))).toContain('no está conectada')
    expect(motivoSinPedidos(lectura('sinActivar'))).toContain('no está activada')
    expect(motivoSinPedidos(lectura('sinRevisar'))).toContain('primera revisión')
    expect(motivoSinPedidos(lectura('conError'))).toBe('La lectura de Tienda Nube tiene un error: avisale a un administrador.')
    expect(motivoSinPedidos(lectura('conError', 'Token inválido'))).toBe('La lectura de Tienda Nube tiene un error: Token inválido.')
    expect(motivoSinPedidos(lectura('alDia'))).toContain('al día')
    expect(motivoSinPedidos(undefined)).toBeNull()
  })
})

describe('sale del local', () => {
  const todo = () => true
  const local = { cantidad: 3, sobrante: 0, sinDato: false }
  it('sólo para productos marcados Local, emparejados y con permiso de armar', () => {
    const p = detalle({ estado: 'Armando', tomadoPorMi: true })
    expect(accionesLocal(p, linea({ local }), todo)).toEqual(['sale'])
    expect(accionesLocal(p, linea(), todo)).toEqual([])
    expect(accionesLocal(p, linea({ local, estado: 'SinEmparejar' }), todo)).toEqual([])
    expect(accionesLocal(p, linea({ local }), () => false)).toEqual([])
  })
  it('lo usa quien tiene tomado el pedido, o cuando salió sin registrar', () => {
    expect(accionesLocal(detalle({ estado: 'Armando', tomadoPorMi: false }), linea({ local }), todo)).toEqual([])
    expect(accionesLocal(detalle({ salioSinRegistrar: true }), linea({ local }), todo)).toEqual(['sale'])
    expect(accionesLocal(detalle({ estado: 'Armando', tomadoPorMi: true, cancelado: true }), linea({ local }), todo)).toEqual([])
  })
  it('se deshace antes del control y, si sobra, se confirma que volvió', () => {
    const salio = linea({ local, retirado: 1, delLocal: 1, falta: 0 })
    expect(accionesLocal(detalle({ estado: 'Armado' }), salio, todo)).toEqual(['deshacer'])
    expect(accionesLocal(detalle({ estado: 'Armado', lineas: [linea({ controlado: 1 })] }), salio, todo)).toEqual([])
    expect(accionesLocal(detalle({ estado: 'Controlado' }), salio, todo)).toEqual([])
    const sobra = linea({ local, retirado: 1, delLocal: 1, falta: 0, sobra: 1 })
    expect(accionesLocal(detalle({ estado: 'Armado', cancelado: true }), sobra, todo)).toEqual(['volver'])
  })
  it('lo que sobra del depósito no incluye lo que salió del local', () => {
    expect(sobraDelDeposito(linea({ retirado: 3, delLocal: 2, sobra: 3 }))).toBe(1)
    expect(sobraDelDeposito(linea({ retirado: 3, delLocal: 0, sobra: 2 }))).toBe(2)
    expect(sobraDelDeposito(linea({ retirado: 2, delLocal: 2, sobra: 2 }))).toBe(0)
  })
})

describe('el estado sigue a Tienda Nube', () => {
  it('embalado en Tienda Nube es una marca, no «salió»', () => {
    expect(marcas(fila({ envioTienda: 'unshipped' }))).toEqual([{ texto: 'Embalado en Tienda Nube', tipo: 'info' }])
    expect(marcas(fila({ envioTienda: 'unshipped', estado: 'Despachado' }))).toEqual([])
    expect(marcas(fila({ salioSinRegistrar: true, estado: 'Despachado', envioTienda: 'shipped' }))).toEqual([{ texto: 'Falta registrar de dónde salió', tipo: 'danger' }])
  })
  it('dice el envío de Tienda Nube en palabras', () => {
    expect(['unpacked', 'unshipped', 'shipped', 'delivered', 'partially_packed', 'partially_fulfilled', null].map(textoEnvioTienda))
      .toEqual(['Sin embalar', 'Embalado', 'Despachado', 'Entregado', 'Embalado en parte', 'Despachado en parte', 'Sin dato'])
  })
  it('«hace X» y la última revisión', () => {
    const ahora = Date.parse('2026-12-28T12:00:00Z')
    expect(hace('2026-12-28T11:59:30Z', ahora)).toBe('recién')
    expect(hace('2026-12-28T11:57:00Z', ahora)).toBe('hace 3 min')
    expect(hace('2026-12-28T09:00:00Z', ahora)).toBe('hace 3 h')
    expect(hace('2026-12-27T09:00:00Z', ahora)).toBe('hace 1 día')
    const t = { estado: 'alDia' as const, ultimaExitosa: '2026-12-28T11:50:00Z', ultimaRevision: '2026-12-28T11:58:00Z', error: null }
    expect(ultimaRevision(t, ahora)).toBe('Última revisión hace 2 min')
    expect(ultimaRevision({ ...t, ultimaRevision: null }, ahora)).toBe('Última revisión hace 10 min')
    expect(ultimaRevision({ ...t, estado: 'sinActivar' }, ahora)).toBeNull()
    expect(ultimaRevision({ ...t, estado: 'sinRevisar', ultimaRevision: null, ultimaExitosa: null }, ahora)).toBe('Todavía no se revisó Tienda Nube')
  })
})

describe('paradas del minimapa', () => {
  const u = (codigo: string, x: number, cantidad = 3, reservado = 0) => ({
    ubicacion: { id: codigo, codigo, tipo: 'rack', descripcion: codigo, activa: true, estanteriaId: codigo, zonaId: null }, cantidad, disponible: cantidad, reservado, x, y: 0,
  }) as LineaDetalle['ubicaciones'][number]
  it('numera lo del depósito en el orden sugerido y deja al final lo del local y lo sin ubicar', () => {
    const p = detalle({ lineas: [
      linea({ id: 'lejos', sku: 'L', ubicaciones: [u('P09', 9)] }),
      linea({ id: 'cerca', sku: 'C', falta: 2, ubicaciones: [u('P01', 1)] }),
      linea({ id: 'local', sku: 'X', local: { cantidad: 2, sobrante: 0, sinDato: false } }),
      linea({ id: 'sin', sku: 'S' }),
      linea({ id: 'hecha', sku: 'H', falta: 0, ubicaciones: [u('P02', 2)] }),
    ] })
    const r = paradasDelPedido(p)
    expect(r.map(x => [x.linea.id, x.numero, x.tipo])).toEqual([['cerca', 1, 'deposito'], ['lejos', 2, 'deposito'], ['local', null, 'local'], ['sin', null, 'sinUbicar']])
    expect(r[0]!.sacar).toBe(2)
  })
  it('elige la ubicación del piso filtrado aunque otra tenga más reservas',()=>{
    const a=u('A',1,8,4), b=u('B',3,2,1)
    a.ubicacion.plantaId='baja'
    b.ubicacion.plantaId='alta'
    const pedido=detalle({lineas:[linea({ubicaciones:[a,b]})]})
    expect(paradasDelPedido(pedido,'alta')[0]?.principal?.ubicacion.codigo).toBe('B')
    expect(recorrido([pedido],'alta').map(p=>p.ubicacion.codigo)).toEqual(['B'])
    expect(paradasDelPedido(pedido,'otra')).toEqual([])
  })
  it('si está en varios lugares, primero el reservado', () => {
    const r = paradasDelPedido(detalle({ lineas: [linea({ ubicaciones: [u('P01', 1, 9), u('P05', 5, 1, 1)] })] }))
    expect(r[0]!.principal!.ubicacion.codigo).toBe('P05')
    expect(r[0]!.otras.map(o => o.ubicacion.codigo)).toEqual(['P01'])
  })
})
