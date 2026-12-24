import type { AccesoRack } from './acceso'
import type { Estanteria } from './modelo'
import { largoInicial } from './modulosRack'

export type Configuracion = { estacion?: string | null } & (
  | { tipo: 'Rack'; acceso?: AccesoRack | null }
  | { tipo: 'Modular' }
  | { tipo: 'Mesa'; colorSuperficie: string; estanteInferior: boolean; superficie?: 'Lisa'|'Tapizada'|'Madera'|null; estanteSuperior?: boolean|null; accesorios?: import('./estaciones').Accesorio[]|null }
  | { tipo: 'Cajones'; mostrarCajones: boolean })

export type TipoMueble = Configuracion['tipo']
type Elemento = { mueble?: Configuracion | null }
type Medidas = Pick<Estanteria, 'ancho' | 'profundidad' | 'alto' | 'niveles' | 'posicionesPorNivel'>
interface Ficha<T extends TipoMueble> {
  nombre: string
  almacena: boolean
  estructura: 'metal' | 'nichos' | 'mesa'
  filas: string
  columnas: string
  inicial: Medidas
  opciones: Extract<Configuracion, { tipo: T }>
}

const nichos = { almacena: true, estructura: 'nichos', filas: 'Filas', columnas: 'Columnas' } as const

export const catalogo: { [T in TipoMueble]: Ficha<T> } = {
  Rack: {
    nombre: 'Rack metálico', almacena: true, estructura: 'metal', filas: 'Niveles', columnas: 'Espacios por nivel',
    inicial: { ancho: largoInicial, profundidad: 0.5, alto: 2, niveles: 4, posicionesPorNivel: 1 },
    opciones: { tipo: 'Rack' },
  },
  Modular: {
    ...nichos, nombre: 'Mueble modular',
    inicial: { ancho: 1.6, profundidad: 0.45, alto: 2, niveles: 5, posicionesPorNivel: 4 },
    opciones: { tipo: 'Modular' },
  },
  Mesa: {
    nombre: 'Mesa de despacho', almacena: false, estructura: 'mesa', filas: '', columnas: '',
    inicial: { ancho: 1.8, profundidad: 0.8, alto: 0.9, niveles: 0, posicionesPorNivel: 0 },
    opciones: { tipo: 'Mesa', colorSuperficie: '#1942ac', estanteInferior: true },
  },
  Cajones: {
    ...nichos, nombre: 'Mueble para cajones',
    inicial: { ancho: 1.2, profundidad: 0.5, alto: 2.4, niveles: 6, posicionesPorNivel: 3 },
    opciones: { tipo: 'Cajones', mostrarCajones: true },
  },
}

export const tipoDe = (e: Elemento) => e.mueble?.tipo ?? 'Rack'
export const ficha = (e: Elemento) => catalogo[tipoDe(e)]
export const almacena = (e: Elemento) => ficha(e).almacena

export function crearMueble(tipo: TipoMueble, datos: Pick<Estanteria, 'id' | 'pasillo' | 'numero' | 'x' | 'y' | 'sectorId'>): Estanteria {
  const def = catalogo[tipo]
  return { ...datos, ...def.inicial, rotacion: 0, mueble: { ...def.opciones } }
}

export function copiarMueble(e: Estanteria): Estanteria {
  const mueble = e.mueble
  const opciones = mueble?.tipo === 'Rack' && mueble.acceso
    ? { ...mueble, acceso: { ...mueble.acceso, fondos: mueble.acceso.fondos.map(f => ({ ...f })) } }
    : mueble && { ...mueble }
  return { ...e, mueble: opciones, distribucion: e.distribucion && {
    ...e.distribucion, ajustes: e.distribucion.ajustes.map(a => ({ ...a })),
  } }
}

export const conCajones = (e: Elemento) => e.mueble?.tipo === 'Cajones' && e.mueble.mostrarCajones
