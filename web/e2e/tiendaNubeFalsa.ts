import { randomBytes } from 'node:crypto'
import { createServer, type IncomingMessage, type Server } from 'node:http'
import { BASE, PUERTO_TN } from './entorno'

/** Datos inventados: no son de ninguna aplicación ni tienda real. */
export const TIENDA_FALSA = 4242
export const APP_FALSA = '9001'
export const SECRETO_TN_FALSO = 'secreto-falso-e2e-0123456789abcdef'
export const TOKEN_TN_FALSO = 'token-tn-falso-e2e-0000-abcdef'
export const URL_TN = `http://localhost:${PUERTO_TN}`
export const NOMBRE_TIENDA_FALSA = 'Empire de pruebas'
export const OTRA_TIENDA_FALSA = 5353
/** Tokens de «aplicaciones a medida» inventados. */
export const TOKEN_A_MEDIDA = 'token-a-medida-e2e-0000-aaaa'
export const TOKEN_A_MEDIDA_NUEVO = 'token-a-medida-e2e-0000-bbbb'
export const TOKEN_SIN_PRODUCTOS = 'token-a-medida-e2e-0000-cccc'
export const TOKEN_OTRA_TIENDA = 'token-a-medida-e2e-0000-dddd'
export const TOKENS_TN_FALSOS = [TOKEN_TN_FALSO, TOKEN_A_MEDIDA, TOKEN_A_MEDIDA_NUEVO, TOKEN_SIN_PRODUCTOS, TOKEN_OTRA_TIENDA]

export interface ProductoTn { sku: string | null; nombre: string; cantidad: number; variante?: number; valores?: string[]; kit?: boolean }
export interface PedidoTn {
  id: number
  numero: number
  productos: ProductoTn[]
  pago?: 'paid' | 'pending' | 'refunded'
  envio?: 'unpacked' | 'unshipped' | 'shipped' | 'delivered' | 'partially_packed' | 'partially_fulfilled'
  estado?: 'open' | 'closed' | 'cancelled'
  retiro?: boolean
  /** «local» (retiro en Empire Padel), «sucursal» (el «Punto de retiro» del correo, un envío) o «domicilio». Sin dato, según retiro. */
  entrega?: 'local' | 'sucursal' | 'domicilio'
  /** El nombre del comprador (inventado). */
  comprador?: string
  /** Horas desde el pago (para la antigüedad). */
  horas?: number
  /** Horas desde la última modificación en la tienda (sin dato, ahora): uno viejo no entra en la revisión por fecha. */
  modificadoHace?: number
}

/** Tienda Nube escribe la zona sin «:». */
const fecha = (d: Date) => d.toISOString().replace(/\.\d{3}Z$/, '+0000')

/** Un pedido como lo manda Tienda Nube, con datos del comprador que MoroRack no tiene que guardar. */
const ENTREGAS = {
  local: { tipo: 'pickup', transportista: 'locale', opcion: 'Empire Padel' },
  sucursal: { tipo: 'pickup', transportista: 'api', opcion: 'Punto de retiro' },
  domicilio: { tipo: 'ship', transportista: 'api', opcion: 'Correo Argentino a domicilio' },
} as const

function comoTn(p: PedidoTn, modificado: Date) {
  const pagado = new Date(modificado.getTime() - (p.horas ?? 1) * 3600_000)
  const e = ENTREGAS[p.entrega ?? (p.retiro ? 'local' : 'domicilio')]
  const nombre = p.comprador ?? 'Ana Compradora'
  return {
    id: p.id, number: p.numero, token: 'tok', store_id: TIENDA_FALSA,
    contact_name: nombre, contact_email: 'ana@ejemplo.com', contact_phone: '+54 11 5555-0000', note: 'Tocar timbre 3B',
    customer: { id: 55, name: nombre, email: 'ana@ejemplo.com', phone: '+54 11 5555-0000' },
    shipping_address: { name: 'Ana Compradora', address: 'Calle Falsa', number: '123', city: 'Rosario' },
    status: p.estado ?? 'open', payment_status: p.pago ?? 'paid', shipping_status: p.envio ?? 'unpacked',
    shipping_pickup_type: e.tipo, shipping: e.transportista === 'locale' ? 'branch' : 'api', shipping_option: e.opcion,
    shipping_store_branch_name: e.transportista === 'locale' ? e.opcion : null,
    fulfillments: [{
      id: `01FO${p.id}`, status: (p.envio ?? 'unpacked') === 'unpacked' ? 'UNPACKED' : 'PACKED',
      shipping: {
        type: e.tipo, carrier: { code: e.transportista, name: e.transportista === 'locale' ? e.opcion : 'Correo Argentino' },
        option: { name: e.opcion, code: p.entrega ?? 'domicilio' }, pickup_details: e.tipo === 'pickup' ? { name: e.opcion } : null,
      },
    }] as unknown[],
    created_at: fecha(new Date(pagado.getTime() - 600_000)), updated_at: fecha(modificado),
    paid_at: (p.pago ?? 'paid') === 'paid' ? fecha(pagado) : null,
    products: p.productos.map((x, i) => ({
      id: p.id * 10 + i, product_id: p.id * 100 + i, variant_id: x.variante ?? p.id * 1000 + i, name: x.nombre, sku: x.sku, price: '1000.00',
      quantity: x.cantidad, variant_values: x.valores ?? [], catalog_kit_id: x.kit ? 77 : null, order_kit_id: null, barcode: null,
    })),
  }
}

const leerCuerpo = (pedido: IncomingMessage) => new Promise<string>((listo) => {
  let texto = ''
  pedido.on('data', (parte) => { texto += parte })
  pedido.on('end', () => listo(texto))
})

/**
 * Responde como la API 2025-03 de Tienda Nube: autorizar (redirige al callback de MoroRack), canjear el código, listar
 * pedidos con filtros y páginas, un pedido y webhooks. Las pruebas cargan y cambian pedidos con POST /__pedidos.
 */
export function arrancarTiendaNubeFalsa(): Promise<Server> {
  const pedidos = new Map<number, ReturnType<typeof comoTn>>()
  const codigos = new Set<string>()
  const webhooks: { id: number; event: string; url: string }[] = []
  /** De qué tienda es cada token y qué puede leer. Las pruebas los revocan y los vuelven a aceptar con POST /__tokens. */
  const todos = 'read_orders,read_products'
  const tokens = new Map<string, { tienda: number; alcances: string }>([
    [TOKEN_TN_FALSO, { tienda: TIENDA_FALSA, alcances: todos }], [TOKEN_A_MEDIDA, { tienda: TIENDA_FALSA, alcances: todos }],
    [TOKEN_A_MEDIDA_NUEVO, { tienda: TIENDA_FALSA, alcances: todos }], [TOKEN_SIN_PRODUCTOS, { tienda: TIENDA_FALSA, alcances: 'read_orders' }],
    [TOKEN_OTRA_TIENDA, { tienda: OTRA_TIENDA_FALSA, alcances: todos }],
  ])
  const revocados = new Set<string>()
  const servidor = createServer(async (pedido, respuesta) => {
    const url = new URL(pedido.url ?? '/', URL_TN)
    const enviar = (estado: number, cuerpo: unknown, encabezados: Record<string, string> = {}) => {
      respuesta.writeHead(estado, { 'Content-Type': 'application/json', ...encabezados })
      respuesta.end(JSON.stringify(cuerpo))
    }
    const cuerpo = pedido.method === 'POST' ? await leerCuerpo(pedido) : ''

    // ——— Para las pruebas ———
    if (url.pathname === '/__pedidos' && pedido.method === 'POST') {
      for (const p of JSON.parse(cuerpo) as PedidoTn[]) pedidos.set(p.id, comoTn(p, new Date(Date.now() - (p.modificadoHace ?? 0) * 3600_000)))
      return enviar(200, { cargados: pedidos.size })
    }
    if (url.pathname === '/__tokens' && pedido.method === 'POST') {
      const { token, activo } = JSON.parse(cuerpo) as { token: string; activo: boolean }
      if (activo) revocados.delete(token); else revocados.add(token)
      return enviar(200, {})
    }
    if (url.pathname === '/__webhooks') return enviar(200, webhooks)

    // ——— El navegador del administrador ———
    const autorizar = /^\/apps\/(\d+)\/authorize$/.exec(url.pathname)
    if (autorizar) {
      if (autorizar[1] !== APP_FALSA) return enviar(404, { error: 'app' })
      const codigo = randomBytes(8).toString('hex')
      codigos.add(codigo)
      const vuelta = `${BASE}/api/tiendanube/callback?code=${codigo}&state=${encodeURIComponent(url.searchParams.get('state') ?? '')}`
      respuesta.writeHead(302, { Location: vuelta })
      return respuesta.end()
    }

    if (!pedido.headers['user-agent']) return enviar(400, { description: 'User-Agent requerido' })
    if (url.pathname === '/apps/authorize/token') {
      const d = JSON.parse(cuerpo || '{}') as Record<string, string>
      if (d.client_id !== APP_FALSA || d.client_secret !== SECRETO_TN_FALSO || d.grant_type !== 'authorization_code' || !codigos.delete(d.code ?? ''))
        return enviar(200, { error: 'invalid_grant', error_description: 'The authorization code has expired' })
      return enviar(200, { access_token: TOKEN_TN_FALSO, token_type: 'bearer', scope: 'read_orders,read_products', user_id: TIENDA_FALSA })
    }
    const recibido = /^Bearer (.+)$/.exec(pedido.headers.authorization ?? '')?.[1] ?? ''
    const duenio = revocados.has(recibido) ? undefined : tokens.get(recibido)
    if (!duenio) return enviar(401, { code: 401, message: 'Unauthorized' })

    const partes = url.pathname.split('/').filter(Boolean)
    if (partes[0] !== '2025-03') return enviar(404, { code: 404 })
    // Con el token de otra tienda, 401.
    if (partes[1] !== String(duenio.tienda)) return enviar(401, { code: 401, message: 'Unauthorized' })
    if ((partes[2] === 'orders' || partes[2] === 'products') && !duenio.alcances.split(',').includes(`read_${partes[2]}`))
      return enviar(403, { code: 403, message: 'Forbidden' })
    if (partes[2] === 'store')
      return enviar(200, { id: duenio.tienda, name: { es: duenio.tienda === TIENDA_FALSA ? NOMBRE_TIENDA_FALSA : 'Otra tienda' }, original_domain: 'empire-pruebas.mitiendanube.com' })
    if (partes[2] === 'products') return enviar(200, [])
    const limite = { 'x-rate-limit-limit': '40', 'x-rate-limit-remaining': '39', 'x-rate-limit-reset': '500' }
    // Sin aggregates=fulfillment_orders, sólo los Id de las órdenes de despacho.
    const conDespachos = (p: ReturnType<typeof comoTn>) => url.searchParams.get('aggregates') === 'fulfillment_orders'
      ? p : { ...p, fulfillments: p.fulfillments.map(f => (f as { id: string }).id) }
    if (partes[2] === 'orders' && partes.length === 4) {
      const p = pedidos.get(Number(partes[3]))
      return p ? enviar(200, conDespachos(p), limite) : enviar(404, { code: 404 })
    }
    if (partes[2] === 'orders') {
      const q = url.searchParams
      let lista = [...pedidos.values()]
      for (const [filtro, campo] of [['payment_status', 'payment_status'], ['status', 'status'], ['shipping_status', 'shipping_status']] as const) {
        const v = q.get(filtro)
        if (v && v !== 'any') lista = lista.filter(p => p[campo] === v)
      }
      // Como la tienda: el número, o un texto en el nombre del comprador.
      const buscar = q.get('q')
      if (buscar) lista = lista.filter(p => String(p.number) === buscar || p.contact_name.toLowerCase().includes(buscar.toLowerCase()))
      const desde = q.get('updated_at_min')
      if (desde) lista = lista.filter(p => new Date(p.updated_at.replace('+0000', 'Z')) >= new Date(desde))
      lista.sort((a, b) => b.id - a.id)
      const porPagina = Math.min(Number(q.get('per_page') ?? 30), 200)
      const pagina = Number(q.get('page') ?? 1)
      const lote = lista.slice((pagina - 1) * porPagina, pagina * porPagina)
      if (!lote.length && pagina > 1) return enviar(404, { code: 404, description: `Last page is ${pagina - 1}` })
      return enviar(200, lote.map(conDespachos), { ...limite, 'x-total-count': String(lista.length) })
    }
    if (partes[2] === 'webhooks' && pedido.method === 'POST') {
      const d = JSON.parse(cuerpo || '{}') as { event: string; url: string }
      const w = { id: webhooks.length + 1, event: d.event, url: d.url }
      webhooks.push(w)
      return enviar(201, w)
    }
    if (partes[2] === 'webhooks') return enviar(200, webhooks)
    return enviar(404, { code: 404 })
  })
  return new Promise((listo, fallo) => servidor.once('error', fallo).listen(PUERTO_TN, 'localhost', () => listo(servidor)))
}

/** Carga o cambia pedidos en la tienda falsa (la fecha de modificación queda en «ahora»). */
export async function enLaTienda(...lista: PedidoTn[]) {
  const r = await fetch(`${URL_TN}/__pedidos`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(lista) })
  if (!r.ok) throw new Error(`Tienda falsa: ${r.status}`)
}
