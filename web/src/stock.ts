/** Stock por ubicación: lo que no depende de la pantalla (lecturas, cantidades y los pasos de guardar, mover y retirar). */

export type Modo = 'guardar' | 'mover' | 'retirar' | 'consultar'
/** «piso»: piso o pallet. «sector»: el sector entero, sin estante exacto. */
export type TipoUbicacion = 'rack' | 'modular' | 'cajones' | 'zona' | 'piso' | 'sector' | 'contenedor'

export interface FichaUbicacion {
  plantaId?:string
  id: string
  codigo: string
  tipo: TipoUbicacion
  descripcion: string
  activa: boolean
  estanteriaId: string | null
  zonaId: string | null
  /** Si es la ubicación de un sector. */
  sectorId?: string | null
}

export interface ArticuloStock {
  marcaLocal?: string | null
  categoriaLocal?: string | null
  id: string
  codigo: string
  nombre: string
  talle: string | null
  color: string | null
  codigosBarra: string[]
  stockDux: number | null
  activo: boolean
  noSeGuarda: boolean
  /** Está físicamente en el local (no tiene ubicación en el plano). */
  enLocal?: boolean
  ubicacionFija: { id: string; codigo: string | null } | null
}

export type Lectura =
  | { tipo: 'ubicacion'; ubicacion: FichaUbicacion }
  | { tipo: 'articulo'; articulos: ArticuloStock[] }
  | { tipo: 'mesa' | 'mueble' | 'inactiva' | 'nada'; mensaje: string }

export const CANTIDAD_MAXIMA = 1_000_000

/**
 * Una cantidad escrita a mano: con coma o con punto decimal (el teclado numérico de la tablet pone punto), hasta tres
 * decimales y sin separador de miles. «1.000» es uno, no mil: para mil se escribe «1000».
 */
export function leerCantidad(texto: string): number | null {
  const limpio = texto.trim().replace(/\s/g, '')
  if (!/^\d+([.,]\d{1,3})?$/.test(limpio) && !/^[.,]\d{1,3}$/.test(limpio)) return null
  const n = Number(limpio.replace(',', '.'))
  return n > 0 && n <= CANTIDAD_MAXIMA ? n : null
}

/** «*3», «x3» o «×3» en el campo de lectura: la cantidad del próximo producto, sin tocar el mouse. */
export function cantidadEscrita(texto: string): number | null {
  const m = /^\s*[*x×]\s*(\S+)\s*$/i.exec(texto)
  return m ? leerCantidad(m[1]!) : null
}

/**
 * Lo que manda la pistola: el código y un Enter (a veces un Tab). Se sacan los espacios y los caracteres de control que
 * agregan algunos lectores (prefijos AIM como «]C1», separadores GS).
 */
export function limpiarLectura(texto: string): string {
  // eslint-disable-next-line no-control-regex
  return texto.replace(/[\x00-\x1f\x7f]/g, '').replace(/^\][A-Za-z]\d/, '').trim()
}

const formato = new Intl.NumberFormat('es-AR', { maximumFractionDigits: 3 })
export const verCantidad = (n: number) => formato.format(n)

/** «Talle 41.5, Blanco», o vacío si no tiene variantes. */
export function variante(a: Pick<ArticuloStock, 'talle' | 'color'>): string {
  return [a.talle && `Talle ${a.talle}`, a.color].filter(Boolean).join(', ')
}

/** Lo que hace falta para nombrar un producto en pantalla. El código de Dux (SKU) no se muestra: sólo sirve para emparejar. */
export interface Nombrable {
  nombre?: string | null
  talle?: string | null
  color?: string | null
  codigosBarra?: readonly string[] | null
  marcaLocal?: string | null
  categoriaLocal?: string | null
}

/** El código de barras más chico (el más corto; entre iguales, el primero en orden), o null si no tiene. */
export function barrasMasChico(barras?: readonly string[] | null): string | null {
  const lista = (barras ?? []).map((b) => b.trim()).filter(Boolean)
  if (!lista.length) return null
  return [...lista].sort((x, y) => x.length - y.length || x.localeCompare(y))[0]!
}

/** «Paleta Serie Blue 41.5 Blanco · 7790001»: nombre, talle y color, y el código de barras más chico si tiene. */
export function nombreCompleto(a: Nombrable): string {
  const base = [a.nombre?.trim() || 'Producto sin nombre', a.talle, a.color].filter(Boolean).join(' ')
  const barras = barrasMasChico(a.codigosBarra)
  return barras ? `${base} · ${barras}` : base
}

/**
 * Los nombres de una lista, distintos entre sí: si dos se ven iguales (sin código de barras que los separe), se agrega la
 * marca y, si hace falta, la categoría.
 */
export function nombresDistintos<T extends Nombrable & { id: string }>(lista: readonly T[]): Map<string, string> {
  const nombres = new Map(lista.map((a) => [a.id, nombreCompleto(a)]))
  for (const extra of [(a: T) => a.marcaLocal, (a: T) => a.categoriaLocal]) {
    const cuenta = new Map<string, number>()
    for (const n of nombres.values()) cuenta.set(n, (cuenta.get(n) ?? 0) + 1)
    for (const a of lista) {
      const n = nombres.get(a.id)!
      const mas = extra(a)?.trim()
      if ((cuenta.get(n) ?? 0) > 1 && mas) nombres.set(a.id, `${n} · ${mas}`)
    }
  }
  return nombres
}

/** Lo que hay que agregar a cada nombre para que no se confunda con otro de la lista (vacío si ya se distingue). */
export function distintivos<T extends Nombrable & { id: string }>(lista: readonly T[]): Map<string, string> {
  const nombres = nombresDistintos(lista)
  return new Map(lista.map((a) => [a.id, nombres.get(a.id)!.slice(nombreCompleto(a).length).replace(/^ · /, '')]))
}

// ——— Los pasos ———

/** Dónde se está trabajando: en guardar sólo hay destino; en retirar, origen; en mover, los dos. */
export interface Paso {
  modo: Modo
  origen: FichaUbicacion | null
  destino: FichaUbicacion | null
}

export const pasoInicial = (modo: Modo): Paso => ({ modo, origen: null, destino: null })

/** Se escaneó una ubicación. En mover, la primera es de dónde sale y la segunda a dónde va; una tercera empieza de nuevo. */
export function conUbicacion(p: Paso, u: FichaUbicacion): Paso {
  switch (p.modo) {
    case 'guardar': return { ...p, destino: u }
    case 'retirar': return { ...p, origen: u }
    case 'mover':
      if (!p.origen || p.destino) return { ...p, origen: u, destino: null }
      return p.origen.id === u.id ? p : { ...p, destino: u }
    default: return p
  }
}

/** Qué falta antes de poder escanear productos, o null si está listo. */
export function falta(p: Paso): string | null {
  switch (p.modo) {
    case 'guardar': return p.destino ? null : 'Escaneá la ubicación donde vas a guardar.'
    case 'retirar': return p.origen ? null : 'Escaneá la ubicación de donde sacás.'
    case 'mover':
      if (!p.origen) return 'Escaneá la ubicación de donde sale.'
      return p.destino ? null : `Ahora escaneá a dónde va lo de ${p.origen.codigo}.`
    default: return null
  }
}

/**
 * Lo que se le pide a la API por cada producto leído. `faltaVista`: al guardar «todo lo que falta», lo que faltaba al tocar
 * el botón; si otra persona ubicó algo en el medio, la API no guarda y devuelve lo que falta ahora.
 */
export function pedidoDe(p: Paso, articuloId: string, cantidad: number, faltaVista?: number) {
  if (falta(p)) return null
  return { articuloId, cantidad, desdeId: p.origen?.id ?? null, haciaId: p.destino?.id ?? null, ...(faltaVista !== undefined ? { faltaVista } : {}) }
}

// ——— El local ———

/** Lo que la API calcula para un producto marcado Local: no es un conteo, sale de Dux. */
export interface DatosLocal { cantidad: number | null; sobrante: number; sinDato: boolean }

/** «Local: 4 (según Dux)», con el sobrante si se ubicó de más, o «sin dato» si Dux no informa stock. */
export function textoLocal(l: DatosLocal | null | undefined): string | null {
  if (!l) return null
  if (l.sinDato || l.cantidad === null) return 'Local: sin dato (Dux no informa stock)'
  return `Local: ${verCantidad(l.cantidad)} (según Dux)${l.sobrante > 0 ? `, sobrante ${verCantidad(l.sobrante)}` : ''}`
}

/** La indicación de arriba del campo. */
export function indicacion(p: Paso): string {
  if (p.modo === 'consultar') return 'Escaneá una ubicación o un producto.'
  return falta(p) ?? (p.modo === 'guardar' ? `Escaneá los productos que guardás en ${p.destino!.codigo}.`
    : p.modo === 'retirar' ? `Escaneá los productos que sacás de ${p.origen!.codigo}.`
    : `Escaneá los productos que pasan de ${p.origen!.codigo} a ${p.destino!.codigo}.`)
}

// ——— Lecturas confiables ———

/**
 * Un identificador por lectura. `randomUUID` sólo existe en páginas seguras (https o localhost); en una red local por
 * http se arma igual con `getRandomValues`, que existe siempre.
 */
export function nuevoIdLectura(): string {
  if (typeof crypto.randomUUID === 'function') return crypto.randomUUID()
  const b = crypto.getRandomValues(new Uint8Array(16))
  b[6] = (b[6]! & 0x0f) | 0x40
  b[8] = (b[8]! & 0x3f) | 0x80
  const h = [...b].map(x => x.toString(16).padStart(2, '0')).join('')
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`
}

const dormir = (ms: number) => new Promise<void>(listo => setTimeout(listo, ms))

/**
 * Repite el pedido mientras el error sea de red (la respuesta no llegó). Como el pedido lleva su identificador de
 * lectura, repetirlo nunca registra dos veces. Un error con respuesta (409, 400) no se repite.
 */
export async function conReintentos<T>(pedido: () => Promise<T>, esDeRed: (e: unknown) => boolean, esperas = [700, 2000, 4000], esperar = dormir): Promise<T> {
  for (let intento = 0; ; intento++) {
    try {
      return await pedido()
    } catch (e) {
      if (!esDeRed(e) || intento >= esperas.length) throw e
      await esperar(esperas[intento]!)
    }
  }
}

/** Qué resultó de una lectura: bien, mal, o quedó esperando que la persona elija algo. */
export type ResultadoLectura = 'bien' | 'mal' | 'eleccion'

/**
 * Las lecturas de la pistola, en orden y de a una. Mientras haya una elección pendiente (la variante, «otro artículo en
 * la gaveta», reintentar tras un corte) no se toma ninguna lectura nueva: se avisa que hay que repetirla después. Si una
 * lectura sale mal o deja una elección pendiente, las que esperaban en la cola se descartan, con aviso.
 */
export class ColaDeLecturas {
  private cola: string[] = []
  private procesando = false

  constructor(
    private readonly procesar: (texto: string) => Promise<ResultadoLectura>,
    /** Qué falta elegir, o null si nada. */
    private readonly pendiente: () => string | null,
    private readonly avisar: (texto: string) => void,
  ) {}

  private eligiendo = false

  get ocupada() { return this.procesando || this.eligiendo }

  /**
   * Registra lo que se eligió (la variante, guardar igual, reintentar). Mientras tanto no entra ninguna lectura: si el
   * pedido falla por red, la elección nueva no puede pisar a otra.
   */
  async elegir(accion: () => Promise<ResultadoLectura>): Promise<ResultadoLectura> {
    if (this.ocupada) return 'mal'
    this.eligiendo = true
    try {
      return await accion()
    } finally {
      this.eligiendo = false
    }
  }

  async leer(texto: string): Promise<void> {
    if (!texto) return
    if (this.eligiendo) {
      this.avisar(`Se está registrando lo que elegiste. La lectura «${texto}» no se tomó: repetila.`)
      return
    }
    const falta = this.pendiente()
    if (falta) {
      this.avisar(`Falta elegir ${falta}. La lectura «${texto}» no se tomó: repetila después de elegir.`)
      return
    }
    this.cola.push(texto)
    if (this.procesando) return
    this.procesando = true
    try {
      while (this.cola.length) {
        const resultado = await this.procesar(this.cola.shift()!)
        if (resultado === 'bien' || !this.cola.length) continue
        const descartadas = this.cola
        this.cola = []
        const porque = resultado === 'eleccion' ? ' porque falta elegir' : ''
        this.avisar(descartadas.length === 1
          ? `Se descartó la lectura siguiente («${descartadas[0]}»)${porque}: volvé a escanearla.`
          : `Se descartaron las ${descartadas.length} lecturas siguientes${porque}: volvé a escanearlas.`)
      }
    } finally {
      this.procesando = false
    }
  }
}
