import { perimetro, preparar } from './perimetro'
import { almacena, copiarMueble, type Configuracion } from './mobiliario'
import type { Distribucion } from './modulosRack'
import { errorContorno, quedaFuera } from './contorno'

/**
 * El plano del depósito tal como lo guarda la API. Medidas en metros; X hacia la derecha, Y hacia abajo y la altura
 * aparte. Todo se ubica por su centro y su giro (grados, en el sentido de las agujas del reloj visto desde arriba).
 */

export interface DatosPlano {
  nombre: string
  ancho: number
  largo: number
  alto: number
  croquisEscala: number
  croquisX: number
  croquisY: number
  croquisOpacidad: number
  /** La forma real, si no es un rectángulo: los puntos en orden. Con contorno, ancho y largo salen de sus puntos. */
  contorno?: Punto[] | null
  exclusiones?: Punto[][] | null
}

export interface Croquis { tipo: string; anchoPx: number; altoPx: number; huella: string }

export interface Rectangulo { x: number; y: number; ancho: number; largo: number; rotacion: number }

export interface Sector extends Rectangulo { id: string; nombre: string; color: string }

export type TipoZona = 'Recepcion' | 'Embalaje' | 'Cuarentena' | 'Salon'

export interface Zona extends Rectangulo { id: string; tipo: TipoZona; nombre: string; codigo: string }

// Contrato físico compartido. El nombre Estanteria se conserva en la API histórica.
export interface MuebleFisico {
  mueble?: Configuracion | null
  id: string
  pasillo: number
  numero: number
  x: number
  y: number
  rotacion: number
  /** El frente, por donde se toma la mercadería. */
  ancho: number
  profundidad: number
  alto: number
  sectorId: string | null
}

export interface Estanteria extends MuebleFisico {
  niveles: number
  posicionesPorNivel: number
  distribucion?: Distribucion | null
  anchoUtilCm?: number | null
  alturaUtilCm?: number | null
}

export interface Documento { plano: DatosPlano; sectores: Sector[]; estanterias: Estanteria[]; zonas: Zona[] }

export interface Ubicacion {
  id: string
  codigo: string
  estanteriaId: string | null
  zonaId: string | null
  nivel: number | null
  posicion: number | null
  impresa: boolean
  impresaEn: string | null
}

/**
 * Lo deja el editor mientras tiene cambios sin guardar (en localStorage, así lo ven las otras pestañas): las etiquetas
 * salen de lo guardado y no se imprimen mientras tanto.
 */
export const CAMBIOS_SIN_GUARDAR = 'mororack.deposito.sinGuardar'

export const GRILLA = 0.1

export const SECTORES_SUGERIDOS: { nombre: string; color: string }[] = [
  { nombre: 'Tenis', color: '#2e7d32' },
  { nombre: 'Pádel', color: '#1565c0' },
  { nombre: 'Bolsos', color: '#6a1b9a' },
  { nombre: 'Indumentaria', color: '#c62828' },
  { nombre: 'Accesorios', color: '#ef6c00' },
  { nombre: 'Poca rotación', color: '#546e7a' },
]

export const ZONAS: Record<TipoZona, { nombre: string; codigo: string; color: string }> = {
  Recepcion: { nombre: 'Recepción', codigo: 'RECEPCION', color: '#00838f' },
  Embalaje: { nombre: 'Embalaje', codigo: 'EMBALAJE', color: '#8d6e63' },
  Cuarentena: { nombre: 'Cuarentena', codigo: 'CUARENTENA', color: '#d81b60' },
  Salon: { nombre: 'Salón', codigo: 'SALON', color: '#7cb342' },
}

const dos = (n: number) => String(n).padStart(2, '0')

export const codigoEstanteria = (e: Pick<Estanteria, 'pasillo' | 'numero'>) => `P${dos(e.pasillo)}-E${dos(e.numero)}`

/** El mismo formato que genera la API: nivel 1 abajo, y la posición sólo si el nivel tiene más de una. */
export function codigoUbicacion(e: Pick<Estanteria, 'pasillo' | 'numero' | 'posicionesPorNivel'>, nivel: number, posicion: number): string {
  const base = `${codigoEstanteria(e)}-N${dos(nivel)}`
  return e.posicionesPorNivel > 1 ? `${base}-C${dos(posicion)}` : base
}

/** Redondea a la grilla de 10 cm, sin arrastrar errores de coma flotante. */
export const ajustar = (v: number, paso = GRILLA) => Math.round(Math.round(v / paso) * paso * 1000) / 1000

export const normalizarGiro = (grados: number) => Math.round((((grados % 360) + 360) % 360) * 100) / 100

export interface Punto { x: number; y: number }

/** Las cuatro esquinas, giradas sobre el centro. */
export function esquinas(r: Rectangulo): Punto[] {
  const a = (r.rotacion * Math.PI) / 180
  const [cos, sin] = [Math.cos(a), Math.sin(a)]
  const [mx, my] = [r.ancho / 2, r.largo / 2]
  return [[-mx, -my], [mx, -my], [mx, my], [-mx, my]].map(([dx, dy]) => ({ x: r.x + dx! * cos - dy! * sin, y: r.y + dx! * sin + dy! * cos }))
}

/** La estantería como rectángulo: el ancho es el frente y el largo, la profundidad. */
export const rectanguloDe = (e: Estanteria): Rectangulo => ({ x: e.x, y: e.y, ancho: e.ancho, largo: e.profundidad, rotacion: e.rotacion })

/**
 * Si dos rectángulos girados se pisan (ejes separadores). Tocarse por un borde no cuenta: dos estanterías pegadas lomo
 * con lomo están bien.
 */
export function seSuperponen(a: Rectangulo, b: Rectangulo, tolerancia = 0.005): boolean {
  const pa = esquinas(a)
  const pb = esquinas(b)
  for (const poligono of [pa, pb]) {
    for (let i = 0; i < 4; i++) {
      const p1 = poligono[i]!
      const p2 = poligono[(i + 1) % 4]!
      const eje = { x: p2.y - p1.y, y: p1.x - p2.x }
      const largo = Math.hypot(eje.x, eje.y)
      const proyectar = (ps: Punto[]) => ps.map((p) => (p.x * eje.x + p.y * eje.y) / largo)
      const [ra, rb] = [proyectar(pa), proyectar(pb)]
      if (Math.max(...ra) <= Math.min(...rb) + tolerancia || Math.max(...rb) <= Math.min(...ra) + tolerancia) return false
    }
  }
  return true
}

/** Si algo de la pieza queda fuera del depósito. Con contorno se mira la superficie, no sólo las esquinas; tocar la pared no cuenta. */
export function fueraDelPlano(r: Rectangulo, plano: Pick<DatosPlano, 'ancho' | 'largo' | 'contorno'>, tolerancia = 0.005): boolean {
  if (plano.contorno?.length) return quedaFuera(esquinas(r), plano.contorno)
  return esquinas(r).some((p) => p.x < -tolerancia || p.y < -tolerancia || p.x > plano.ancho + tolerancia || p.y > plano.largo + tolerancia)
}

export interface Aviso { tipo: 'superpuestas' | 'fuera' | 'repetido' | 'contorno'; texto: string; ids: string[] }

/** Lo que conviene revisar. Los códigos repetidos y un contorno imposible impiden guardar. */
export function avisos(d: Documento): Aviso[] {
  const lista: Aviso[] = []
  const problema = d.plano.contorno ? errorContorno(d.plano.contorno) : null
  if (problema) lista.push({ tipo: 'contorno', texto: problema, ids: [] })
  const porCodigo = new Map<string, Estanteria[]>()
  for (const e of d.estanterias) porCodigo.set(codigoEstanteria(e), [...(porCodigo.get(codigoEstanteria(e)) ?? []), e])
  for (const [codigo, repetidas] of porCodigo)
    if (repetidas.length > 1) lista.push({ tipo: 'repetido', texto: `Hay ${repetidas.length} estanterías con el código ${codigo}.`, ids: repetidas.map((e) => e.id) })
  const porZona = new Map<string, Zona[]>()
  for (const z of d.zonas) porZona.set(z.codigo, [...(porZona.get(z.codigo) ?? []), z])
  for (const [codigo, repetidas] of porZona)
    if (repetidas.length > 1) lista.push({ tipo: 'repetido', texto: `Hay ${repetidas.length} zonas con el código ${codigo}.`, ids: repetidas.map((z) => z.id) })

  // Descartar pares distantes antes del SAT. Con 2000 muebles se
  // evitarán hasta 1.999.000 pruebas de rectángulos girados por edición.
  const cajas = d.estanterias.map(e => {
    const vertices = esquinas(rectanguloDe(e))
    const xs = vertices.map(p => p.x), ys = vertices.map(p => p.y)
    return { e, izq: Math.min(...xs), der: Math.max(...xs), min: Math.min(...ys), max: Math.max(...ys) }
  }).sort((a,b) => a.izq - b.izq)
  for (let i = 0; i < cajas.length; i++)
    for (let j = i + 1; j < cajas.length; j++) {
      const u = cajas[i]!, v = cajas[j]!
      if (u.der <= v.izq) break
      if (u.max <= v.min || v.max <= u.min) continue
      const a = u.e, b = v.e
      if (seSuperponen(rectanguloDe(a), rectanguloDe(b)))
        lista.push({ tipo: 'superpuestas', texto: `${codigoEstanteria(a)} y ${codigoEstanteria(b)} se superponen.`, ids: [a.id, b.id] })
    }
  const planta = perimetro(d.plano)
  for (const e of d.estanterias)
    if (!preparar(planta, e).valida(e)) lista.push({ tipo: 'fuera', texto: `${codigoEstanteria(e)} queda fuera del plano o invade una exclusión.`, ids: [e.id] })
  for (const z of d.zonas) if (fueraDelPlano(z, d.plano)) lista.push({ tipo: 'fuera', texto: `La zona ${z.nombre} queda fuera del plano.`, ids: [z.id] })
  for (const s of d.sectores) if (fueraDelPlano(s, d.plano)) lista.push({ tipo: 'fuera', texto: `El sector ${s.nombre} queda fuera del plano.`, ids: [s.id] })
  return lista
}

/** El primer número libre del pasillo, desde el que se pide. */
export function numeroLibre(estanterias: Estanteria[], pasillo: number, desde = 1): number {
  const usados = new Set(estanterias.filter((e) => e.pasillo === pasillo).map((e) => e.numero))
  let n = Math.max(1, desde)
  while (usados.has(n)) n++
  return n
}

/** Avanza sobre el frente de la estantería (su eje X girado). */
export function desplazar(e: Estanteria, distancia: number): Punto {
  const a = (e.rotacion * Math.PI) / 180
  return { x: ajustar(e.x + distancia * Math.cos(a), 0.001), y: ajustar(e.y + distancia * Math.sin(a), 0.001) }
}

/**
 * Varias iguales en fila a partir de una, a lo largo de su frente, con numeración correlativa: la base es la primera y
 * vuelven las que siguen.
 */
export function fila(base: Estanteria, cantidad: number, separacion: number, nuevoId: () => string): Estanteria[] {
  return Array.from({ length: Math.max(0, cantidad - 1) }, (_, i) => ({
    ...copiarMueble(base),
    id: nuevoId(),
    numero: base.numero + i + 1,
    ...desplazar(base, (i + 1) * (base.ancho + separacion)),
  }))
}

/**
 * Fija la escala del croquis con una medida real: dos puntos marcados (en metros, con la escala de ahora) y la distancia
 * que hay en la realidad. El primer punto queda donde está.
 */
export function calibrar(croquis: { x: number; y: number; escala: number }, p1: Punto, p2: Punto, distanciaReal: number): { x: number; y: number; escala: number } {
  const medida = Math.hypot(p2.x - p1.x, p2.y - p1.y)
  if (!(medida > 0) || !(distanciaReal > 0)) throw new Error('Marcá dos puntos distintos y escribí una distancia mayor que cero.')
  const pixeles = medida / croquis.escala
  const escala = distanciaReal / pixeles
  // El píxel del primer punto, ahora con la escala nueva.
  const px = { x: (p1.x - croquis.x) / croquis.escala, y: (p1.y - croquis.y) / croquis.escala }
  return { escala, x: p1.x - px.x * escala, y: p1.y - px.y * escala }
}

export const ubicacionesDe = (e: Pick<Estanteria, 'niveles' | 'posicionesPorNivel' | 'mueble'>) => almacena(e) ? e.niveles * e.posicionesPorNivel : 0

export function nuevoId(): string {
  // randomUUID existe sólo con https o en localhost; desde una tablet en la red local puede faltar.
  if (typeof crypto.randomUUID === 'function') return crypto.randomUUID()
  const b = crypto.getRandomValues(new Uint8Array(16))
  b[6] = (b[6]! & 0x0f) | 0x40
  b[8] = (b[8]! & 0x3f) | 0x80
  const h = [...b].map((x) => x.toString(16).padStart(2, '0')).join('')
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`
}

export const copia = <T>(v: T): T => JSON.parse(JSON.stringify(v)) as T
