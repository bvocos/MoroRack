import { modulosConSilencio } from './code128'

/** Una ubicación con lo que lleva su etiqueta, como la devuelve GET /api/deposito/etiquetas. */
export interface Etiqueta {
  padre?: string | null
  nichoX?: number | null
  nichoZ?: number | null
  contenedorX?: number | null
  contenedorZ?: number | null
  contenedor?: 'Cajon' | 'Contenedor' | null
  cara?: 'A' | 'B' | 'AB' | null
  pasilloB?: number | null
  id: string
  codigo: string
  estanteriaId: string | null
  zonaId: string | null
  nicho?: boolean
  tramo?: number | null
  nivel: number | null
  posicion: number | null
  pasillo: number | null
  numero: number | null
  niveles: number | null
  posiciones: number | null
  sector: string | null
  zona: string | null
  /** La pegada tiene el código vigente. Si no, está pendiente (nunca se imprimió o cambió el código). */
  impresa: boolean
  codigoImpreso: string | null
  impresaEn: string | null
}

/** El código más largo posible: pasillo, estantería, nivel y posición al máximo. */
export const CODIGO_MAS_LARGO = 'P99-E99-N20-C99'

/** Para probar la impresora y el lector: no es una ubicación y nunca se marca como impresa. */
export const ETIQUETA_PRUEBA: Etiqueta = {
  id: 'prueba', codigo: CODIGO_MAS_LARGO, estanteriaId: null, zonaId: null, nivel: 20, posicion: 99, pasillo: 99, numero: 99,
  niveles: 20, posiciones: 99, sector: null, zona: null, impresa: false, codigoImpreso: null, impresaEn: null,
}

/** Cuánto mide un módulo (la barra más fina), en mm. De mayor a menor: se usa el más grande que entre. */
export const MODULOS = [0.5, 0.375, 0.33, 0.25] as const
export const MODULO_MINIMO = 0.25
/** Lo que se deja libre en cada borde de la etiqueta, además de la zona de silencio. */
export const BORDE = 2

export type TipoFormato = 'rollo' | 'a4'
export interface Formato { tipo: TipoFormato; ancho: number; alto: number }
export const FORMATO_ROLLO: Formato = { tipo: 'rollo', ancho: 100, alto: 50 }
/** Hoja A4 de 3 × 8 (70 × 37 mm), una medida común de hoja autoadhesiva. */
export const FORMATO_A4: Formato = { tipo: 'a4', ancho: 70, alto: 37 }
export const A4 = { ancho: 210, alto: 297 }

/**
 * El módulo para una tanda: el mismo para todas, el más grande en el que entra el código más largo de la tanda. Si ni
 * con 0,25 mm entra, null: hay que avisar, no achicarlo (un módulo más fino no se lee bien).
 */
export function elegirModulo(codigos: string[], anchoEtiqueta: number): number | null {
  if (!codigos.length) return MODULOS[0]
  const modulos = Math.max(...codigos.map(modulosConSilencio))
  const util = anchoEtiqueta - 2 * BORDE
  return MODULOS.find((m) => modulos * m <= util + 1e-9) ?? null
}

/** El ancho mínimo de etiqueta para un código, con el módulo mínimo. */
export const anchoMinimo = (codigo: string) => Math.ceil((modulosConSilencio(codigo) * MODULO_MINIMO + 2 * BORDE) * 10) / 10

/** Cuántas entran en una hoja A4, sin márgenes entre una y otra. */
export function grillaA4(f: Pick<Formato, 'ancho' | 'alto'>): { columnas: number; filas: number; porHoja: number } {
  const columnas = Math.floor(A4.ancho / f.ancho + 1e-9)
  const filas = Math.floor(A4.alto / f.alto + 1e-9)
  return { columnas, filas, porHoja: columnas * filas }
}

/** Qué está mal en la medida, o null. */
export function errorFormato(f: Formato): string | null {
  if (!(f.ancho >= 20 && f.ancho <= 210) || !(f.alto >= 15 && f.alto <= 297)) return 'La etiqueta va de 20 a 210 mm de ancho y de 15 a 297 mm de alto.'
  if (f.tipo === 'a4' && grillaA4(f).porHoja < 1) return 'Con esa medida no entra ninguna en una hoja A4.'
  return null
}

/** Las hojas: en rollo, una etiqueta por página; en A4, de a tantas como entren. */
export function paginas<T>(lista: T[], f: Formato): T[][] {
  const porPagina = f.tipo === 'rollo' ? 1 : Math.max(grillaA4(f).porHoja, 1)
  const hojas: T[][] = []
  for (let i = 0; i < lista.length; i += porPagina) hojas.push(lista.slice(i, i + porPagina))
  return hojas
}

export type Alcance = 'todas' | 'pasillo' | 'estanteria' | 'zona' | 'contenedores' | 'sector'
export interface Filtro { alcance: Alcance; valor: string; soloPendientes: boolean; tramo?: number; nivel?: number }

// De abajo hacia arriba y de izquierda a derecha, con cada contenedor junto a su nicho.
export function ordenFisico(a: Etiqueta, b: Etiqueta) {
  return Number(!a.estanteriaId)-Number(!b.estanteriaId) ||
    (a.pasillo??0)-(b.pasillo??0) || (a.numero??0)-(b.numero??0) ||
    (a.tramo??1)-(b.tramo??1) || Number(a.cara==='B')-Number(b.cara==='B') ||
    (a.nichoZ??a.nivel??0)-(b.nichoZ??b.nivel??0) ||
    (a.nichoX??a.posicion??0)-(b.nichoX??b.posicion??0) ||
    Number(!!a.contenedor)-Number(!!b.contenedor) ||
    (a.contenedorZ??0)-(b.contenedorZ??0) || (a.contenedorX??0)-(b.contenedorX??0) ||
    a.codigo.localeCompare(b.codigo,'es',{numeric:true})
}

/** Las que se eligieron. `valor`: el número de pasillo, el código de estantería (P01-E02) o el Id de la zona. */
export function filtrar(lista: Etiqueta[], f: Filtro): Etiqueta[] {
  return lista.filter((e) => {
    if (f.soloPendientes && e.impresa) return false
    if (f.tramo && (!e.estanteriaId || (e.tramo??1)!==f.tramo)) return false
    if (f.nivel && (!e.estanteriaId || e.nivel!==f.nivel)) return false
    switch (f.alcance) {
      case 'sector': return !!e.estanteriaId && (e.sector??'')===f.valor
      case 'pasillo': return e.estanteriaId !== null && ((e.cara !== 'B' && String(e.pasillo) === f.valor) ||
        ((e.cara === 'AB' || e.cara === 'B') && String(e.pasilloB) === f.valor))
      case 'estanteria': return e.estanteriaId !== null && estanteriaDe(e) === f.valor
      case 'contenedores': return !!e.contenedor && (!f.valor || e.codigo===f.valor)
      case 'zona': return e.zonaId !== null && (f.valor === '' || e.zonaId === f.valor)
      default: return true
    }
  })
}

const dos = (n: number | null) => String(n ?? 0).padStart(2, '0')
export const estanteriaDe = (e: Pick<Etiqueta, 'pasillo' | 'numero'>) => `P${dos(e.pasillo)}-E${dos(e.numero)}`

/** La línea chica de abajo, para quien no tiene el lector a mano. */
export function detalle(e: Etiqueta): string {
  if (e.id === ETIQUETA_PRUEBA.id) return 'PRUEBA: el lector tiene que leer lo de arriba'
  if (e.contenedor) return [e.contenedor === "Cajon" ? "Cajón removible" : "Contenedor removible", e.padre].filter(Boolean).join(' · ')
  if (e.zonaId) return `Zona ${e.zona ?? ''}`.trim()
  const acceso = e.cara === 'AB' ? `A P${e.pasillo} / B P${e.pasilloB}` :
    e.cara ? `Cara ${e.cara} P${e.cara === 'B' ? e.pasilloB : e.pasillo}` : `Pasillo ${e.pasillo}`
  if (e.nicho) return [acceso, 'Mueble '+e.numero, 'Nicho '+e.codigo.split('-').slice(2).join('-')].join(' · ') + (e.sector ? ' — '+e.sector : '')
  const partes = [acceso, `Estantería ${e.numero}`, ...(e.tramo && e.tramo > 1 ? [`Tramo ${e.tramo}`] : []), `Nivel ${e.nivel}`]
  if ((e.posiciones ?? 1) > 1 || e.codigo.includes("-C")) partes.push(`Posición ${e.posicion}`)
  return partes.join(' · ') + (e.sector ? ` — ${e.sector}` : '')
}

/** Alto de letra del código en mm: lo más grande que entre a lo ancho (la letra mono ocupa ~0,6 de su alto). */
export function altoDeLetra(codigo: string, f: Formato): number {
  const porAncho = (f.ancho - 2 * BORDE) / (codigo.length * 0.62)
  return Math.max(3, Math.min(porAncho, f.alto * 0.24, 14))
}
