import { createServer, type Server } from 'node:http'

/** Token inventado: no es de ninguna cuenta de Dux. */
export const TOKEN_DUX_FALSO = 'token-falso-e2e-0000-abcd'

interface Detalle { id: number; talle: string | null; color: string | null; stock: number; barras: string }
interface Item { cod: string; nombre: string; stock?: number; barras?: string[]; detalles?: Detalle[] }

/**
 * El catálogo de las pruebas: los casos del pedido (JO002 en tres talles, ULTRA102 en dos colores, BP1027 y BP1028 con un
 * SKU por talle), un servicio que no se guarda y césped por metro. Los últimos son de la carga inicial: nadie más los toca.
 */
export const ITEMS: Item[] = [
  { cod: 'JO002', nombre: 'Zapatilla Joma Slam', detalles: [
    { id: 11, talle: '41.5', color: 'Blanco', stock: 6, barras: '7790000004150' },
    { id: 12, talle: '42', color: 'Blanco', stock: 4, barras: '7790000004200' },
    { id: 13, talle: '45', color: 'Blanco', stock: 2, barras: '7790000004500' },
  ] },
  { cod: 'ULTRA102', nombre: 'Grip Ultra', detalles: [
    { id: 21, talle: null, color: 'Chocolate', stock: 12, barras: '7790000010201' },
    { id: 22, talle: null, color: 'Vainilla', stock: 8, barras: '7790000010202' },
  ] },
  { cod: 'BP1027', nombre: 'Paleta Bullpadel talle 1', stock: 3, barras: ['7790000102700'] },
  { cod: 'BP1028', nombre: 'Paleta Bullpadel talle 2', stock: 5, barras: ['7790000102800'] },
  { cod: 'PEL-3', nombre: 'Pelotas x3', stock: 40, barras: ['7790000000003'] },
  { cod: 'CESPED', nombre: 'Césped sintético por metro', stock: 25.5, barras: ['7790000009999'] },
  { cod: 'ENVIO', nombre: 'Envío a domicilio', stock: 0 },
  { cod: 'BOLSO-12', nombre: 'Bolso Carga Inicial', stock: 12, barras: ['7790000120012'] },
  { cod: 'MUNEQ-7', nombre: 'Muñequera Ñandú', stock: 7, barras: ['7790000120007'] },
  { cod: 'VISERA-R', nombre: 'Visera del Local Roja', stock: 4, barras: ['7790000120101'] },
  { cod: 'VISERA-A', nombre: 'Visera del Local Azul', stock: 6, barras: ['7790000120102'] },
  { cod: 'GORRA-S', nombre: 'Gorra para Sacar', stock: 3, barras: ['7790000120103'] },
  // Para «no se guarda» de a varios: se sugieren por el nombre (envío, servicio, flete).
  { cod: 'ENV-MOTO', nombre: 'Envío en Moto Express', stock: 5, barras: ['7790000120501'] },
  { cod: 'FLETE-INT', nombre: 'Flete al Interior', stock: 2, barras: ['7790000120502'] },
  { cod: 'SERV-LOC', nombre: 'Servicio de Encordado del Local', stock: 3, barras: ['7790000120503'] },
  { cod: 'CUBRE-1', nombre: 'Cubregrip Elegido Uno', stock: 50, barras: ['7790000120201'] },
  { cod: 'CUBRE-2', nombre: 'Cubregrip Elegido Dos', stock: 50, barras: ['7790000120202'] },
  // Sólo para la clasificación ABC, uno por pantalla: sus salidas son sólo las de esa prueba.
  { cod: 'ABC-COMP', nombre: 'Rotación ABC Computadora', stock: 50, barras: ['7790000120901'] },
  { cod: 'ABC-TAB', nombre: 'Rotación ABC Tablet', stock: 50, barras: ['7790000120902'] },
  { cod: 'ABC-CEL', nombre: 'Rotación ABC Celular', stock: 50, barras: ['7790000120903'] },
  // Sólo para «el estado sigue a Tienda Nube» (tiendanube-estados.spec.ts), uno por caso.
  { cod: 'EST-EMB', nombre: 'Estado Embalado', stock: 5, barras: ['7790000130001'] },
  { cod: 'EST-SIN', nombre: 'Estado Sin Stock Ubicado', stock: 5, barras: ['7790000130002'] },
  { cod: 'EST-CON', nombre: 'Estado Con Stock Ubicado', stock: 4, barras: ['7790000130003'] },
  { cod: 'EST-REG', nombre: 'Estado Registrar Ubicación', stock: 5, barras: ['7790000130004'] },
  { cod: 'EST-TRABA', nombre: 'Estado Trabado de Antes', stock: 5, barras: ['7790000130005'] },
  { cod: 'EST-LISTA', nombre: 'Estado Lista Sola', stock: 5, barras: ['7790000130006'] },
  // Sólo para el local (dispositivos-local.spec.ts), uno por pantalla: A y B se guardan en el LOCAL, P pasa al local, Q vuelve al depósito, F tiene pocas.
  { cod: 'LOC1-A', nombre: 'Local Alfa Computadora', stock: 5, barras: ['7790000150011'] },
  { cod: 'LOC1-B', nombre: 'Local Beta Computadora', stock: 5, barras: ['7790000150012'] },
  { cod: 'LOC1-P', nombre: 'Local Pase Computadora', stock: 10, barras: ['7790000150013'] },
  { cod: 'LOC1-Q', nombre: 'Local Vuelta Computadora', stock: 2, barras: ['7790000150014'] },
  { cod: 'LOC1-F', nombre: 'Poquito Computadora', stock: 1, barras: ['7790000150015'] },
  { cod: 'LOC2-A', nombre: 'Local Alfa Tablet', stock: 5, barras: ['7790000150021'] },
  { cod: 'LOC2-B', nombre: 'Local Beta Tablet', stock: 5, barras: ['7790000150022'] },
  { cod: 'LOC2-P', nombre: 'Local Pase Tablet', stock: 10, barras: ['7790000150023'] },
  { cod: 'LOC2-Q', nombre: 'Local Vuelta Tablet', stock: 2, barras: ['7790000150024'] },
  { cod: 'LOC2-F', nombre: 'Poquito Tablet', stock: 1, barras: ['7790000150025'] },
  { cod: 'LOC3-A', nombre: 'Local Alfa Celular', stock: 5, barras: ['7790000150031'] },
  { cod: 'LOC3-B', nombre: 'Local Beta Celular', stock: 5, barras: ['7790000150032'] },
  { cod: 'LOC3-P', nombre: 'Local Pase Celular', stock: 10, barras: ['7790000150033'] },
  { cod: 'LOC3-Q', nombre: 'Local Vuelta Celular', stock: 2, barras: ['7790000150034'] },
  { cod: 'LOC3-F', nombre: 'Poquito Celular', stock: 1, barras: ['7790000150035'] },
  // Sólo para «nunca se exhibieron» (dispositivos-exhibidos.spec.ts), uno por pantalla: un modelo en dos talles y uno solo.
  { cod: 'EXH1', nombre: 'Exhibir Computadora', detalles: [
    { id: 911, talle: 'S', color: 'Negro', stock: 3, barras: '7790000160011' },
    { id: 912, talle: 'M', color: 'Negro', stock: 4, barras: '7790000160012' },
  ] },
  { cod: 'EXH1-SOLO', nombre: 'Exhibir Solo Computadora', stock: 2, barras: ['7790000160013'] },
  { cod: 'EXH2', nombre: 'Exhibir Tablet', detalles: [
    { id: 921, talle: 'S', color: 'Negro', stock: 3, barras: '7790000160021' },
    { id: 922, talle: 'M', color: 'Negro', stock: 4, barras: '7790000160022' },
  ] },
  { cod: 'EXH2-SOLO', nombre: 'Exhibir Solo Tablet', stock: 2, barras: ['7790000160023'] },
  { cod: 'EXH3', nombre: 'Exhibir Celular', detalles: [
    { id: 931, talle: 'S', color: 'Negro', stock: 3, barras: '7790000160031' },
    { id: 932, talle: 'M', color: 'Negro', stock: 4, barras: '7790000160032' },
  ] },
  { cod: 'EXH3-SOLO', nombre: 'Exhibir Solo Celular', stock: 2, barras: ['7790000160033'] },
  // Sólo para el minimapa del pedido (dispositivos-minimapa.spec.ts): dos en el depósito, uno del local y uno sin ubicar.
  { cod: 'MAPA-1', nombre: 'Minimapa Uno', stock: 30, barras: ['7790000140001'] },
  { cod: 'MAPA-2', nombre: 'Minimapa Dos', stock: 30, barras: ['7790000140002'] },
  { cod: 'MAPA-LOC', nombre: 'Minimapa del Local', stock: 30, barras: ['7790000140003'] },
  { cod: 'MAPA-SIN', nombre: 'Minimapa Sin Ubicar', stock: 30, barras: ['7790000140004'] },
  // Sólo para la prueba de ocupación: mide el volumen de un producto que nadie más guarda.
  { cod: 'OCUP-1', nombre: 'Caja para Ocupación', stock: 10, barras: ['7790000120401'] },
  // Sólo para los ajustes de pedidos: un código con dos talles, un producto real y un servicio que traba pedidos.
  { cod: 'ZAPA-AJ', nombre: 'Zapatilla Ajustes', detalles: [
    { id: 41, talle: '40', color: 'Negro', stock: 5, barras: '7790000120601' },
    { id: 42, talle: '41', color: 'Negro', stock: 5, barras: '7790000120602' },
  ] },
  { cod: 'PALETA-AJ', nombre: 'Paleta Ajustes', stock: 20, barras: ['7790000120603'] },
  { cod: 'ARMADO-AJ', nombre: 'Armado a Medida', stock: 0, barras: ['7790000120604'] },
  // Sólo para los ajustes de Tienda Nube: un código con tres colores (como A206), y Tienda Nube los vende como productos separados.
  { cod: 'SERIE-TN', nombre: 'Paleta Serie', detalles: [
    { id: 71, talle: null, color: 'Azul', stock: 3, barras: '7790000120801' },
    { id: 72, talle: null, color: 'Blanco', stock: 1, barras: '7790000120802' },
    { id: 73, talle: null, color: 'Rojo', stock: 0, barras: '7790000120803' },
  ] },
  // Sólo para las fotos (dispositivos-fotos.spec.ts), uno por pantalla: con variantes, sin foto y con un emparejado dudoso.
  ...[1, 2, 3].flatMap(n => [
    { cod: `FOTO${n}`, nombre: `Remera con Foto ${n}`, detalles: [
      { id: 1700 + n * 10 + 1, talle: 'S', color: null, stock: 5, barras: `77900001700${n}1` },
      { id: 1700 + n * 10 + 2, talle: 'M', color: null, stock: 5, barras: `77900001700${n}2` },
    ] },
    { cod: `FOTO${n}-SIN`, nombre: `Gorra sin Foto ${n}`, stock: 5, barras: [`77900001700${n}3`] },
    { cod: `FOTO${n}-DUDA`, nombre: `Muñequera Dudosa ${n}`, stock: 5, barras: [`77900001700${n}4`] },
  ]),
  // Sólo para «sin SKU a la vista» (sin-sku.spec.ts): dos que se ven iguales, sin código de barras; los distingue la marca.
  { cod: 'SINB-1', nombre: 'Gemelo Sin Barras', stock: 3 },
  { cod: 'SINB-2', nombre: 'Gemelo Sin Barras', stock: 2 },
  // Sólo para «Sale del local»: Dux atrasado (−1), así lo que sale del local supera lo que Dux dice que hay y avisa.
  { cod: 'LOCAL-SL', nombre: 'Muñequera del Local', stock: -1, barras: ['7790000120701'] },
  { cod: 'TOALLA', nombre: 'Toalla por Pantalla', detalles: [
    { id: 31, talle: null, color: 'computadora', stock: 5, barras: '7790000120301' },
    { id: 32, talle: null, color: 'tablet', stock: 5, barras: '7790000120302' },
    { id: 33, talle: null, color: 'celular', stock: 5, barras: '7790000120303' },
  ] },
]

/** Responde como la API v2 de Dux (datos + paginacion + id_solicitud), sólo lo que la sincronización lee. */
export function arrancarDuxFalso(puerto: number): Promise<Server> {
  let solicitud = 0
  const servidor = createServer((pedido, respuesta) => {
    const url = new URL(pedido.url ?? '/', 'http://localhost')
    const ruta = url.pathname.slice(url.pathname.indexOf('/v2/') + 1)
    const enviar = (estado: number, cuerpo: unknown) => {
      respuesta.writeHead(estado, { 'Content-Type': 'application/json' })
      respuesta.end(JSON.stringify(cuerpo))
    }
    if (pedido.headers.authorization !== `Bearer ${TOKEN_DUX_FALSO}`)
      return enviar(401, { error: { codigo: 'NO_AUTORIZADO', mensaje: 'Token inválido o vencido.', id_solicitud: 'req_error' } })
    const pagina = (todos: unknown[]) => {
      const offset = Number(url.searchParams.get('offset') ?? 0)
      const limit = Number(url.searchParams.get('limit') ?? 20)
      const datos = todos.slice(offset, offset + limit)
      enviar(200, { datos, paginacion: { total: todos.length, offset, limit, hay_mas: offset + datos.length < todos.length }, id_solicitud: `req_${++solicitud}` })
    }
    switch (ruta) {
      case 'v2/empresas': return pagina([{ id_empresa: 123, razon_social: 'Empresa de prueba', categoria_fiscal: 'RESPONSABLE_INSCRIPTO', cuit: '30000000000' }])
      case 'v2/sucursales': return pagina([{ id_sucursal: 1, id_empresa: 123, sucursal: 'Casa central' }])
      case 'v2/listas-precio-venta': return pagina([{ id_lista_precio_venta: 1, id_empresa: 123, lista_precio_venta: 'Lista general', incluye_iva: true, descripcion: 'Lista', habilitado: true }])
      case 'v2/depositos': return pagina([{ id_deposito: 1, id_empresa: 123, deposito: 'Depósito de prueba', direccion: 'Calle Falsa 123', habilitado: true }])
      case 'v2/items': {
        // Los deshabilitados se piden aparte: no hay ninguno.
        if (url.searchParams.get('habilitado') === 'false') return pagina([])
        return pagina(ITEMS.map(i => ({
          cod_item: i.cod, item: i.nombre, codigos_barra: i.barras ?? null, costo: 1000, porc_iva: 21,
          precios: [{ id: 1, nombre: 'Lista general', precio: 100 }],
          stock: (i.detalles ?? [{ id: null, talle: null, color: null, stock: i.stock ?? 0, barras: null }]).map(d => ({
            id: 1, nombre: 'Depósito de prueba', stock_real: d.stock, stock_reservado: 0, stock_disponible: d.stock,
            id_det_item: d.id, cod_barra_detalle: d.barras, talle: d.talle, color: d.color,
          })),
          habilitado: true, fecha_creacion: '2025-09-18', ctd_unidades_por_bulto: 1,
        })))
      }
      default: return enviar(404, { error: { codigo: 'NO_ENCONTRADO', mensaje: `No existe ${ruta}.`, id_solicitud: 'req_error' } })
    }
  })
  return new Promise((listo, fallo) => servidor.once('error', fallo).listen(puerto, 'localhost', () => listo(servidor)))
}
