/**
 * El frente de un mueble para elegir dónde guardar: los niveles, nichos o cajones como botones grandes. En un celular no se
 * le puede acertar a una caja chica del 3D; acá cada lugar es un botón, en filas de arriba hacia abajo y de izquierda a
 * derecha mirando el lado elegido. Las posiciones salen de la misma geometría que dibuja el 3D.
 */
import type { Cara } from './deposito/acceso'
import { accesoDe } from './deposito/acceso'
import { ubicaciones3D } from './deposito/escena'
import { ficha, tipoDe } from './deposito/mobiliario'
import type { Estanteria } from './deposito/modelo'
import { verCantidad, type ArticuloStock, type FichaUbicacion } from './stock'

/** Lo que devuelve /stock/lugares por cada ubicación del mueble. */
export interface Lugar {
  ubicacion: FichaUbicacion
  nivel: number | null
  posicion: number | null
  caraB: boolean
  cara: Cara | null
  /** Si es un contenedor: el código del nicho donde está (el nicho no admite stock suelto). */
  dentroDe?: string | null
  contenido: { articulo: ArticuloStock; cantidad: number }[]
}

export interface Celda { lugar: Lugar; titulo: string; detalle: string; ocupada: boolean }
export interface Fila { titulo: string; celdas: Celda[] }
export interface Seccion { titulo: string | null; filas: Fila[] }

/** Lo que hay guardado, en una línea: «Vacío», «3 × Paleta Ultra» o «2 productos · 5». */
export function resumenContenido(c: Lugar['contenido']): string {
  if (!c.length) return 'Vacío'
  if (c.length === 1) return `${verCantidad(c[0]!.cantidad)} × ${c[0]!.articulo.nombre}`
  return `${c.length} productos · ${verCantidad(c.reduce((s, x) => s + x.cantidad, 0))}`
}

/** Con doble acceso, los lugares que se ven desde un lado: los de ese lado y los compartidos. */
export const seVeDesde = (l: Pick<Lugar, 'cara'>, lado: 'A' | 'B') => !l.cara || l.cara === 'AB' || l.cara === lado

export function armarFrente(e: Estanteria, lugares: Lugar[], lado: 'A' | 'B' = 'A'): Seccion[] {
  // Dónde cae cada lugar en el frente: x sobre el frente (desde el centro) y altura de la base.
  const a = (e.rotacion * Math.PI) / 180
  const geometria = new Map(ubicaciones3D(e).map(u => [u.codigo, {
    x: (u.x - e.x) * Math.cos(a) + (u.y - e.y) * Math.sin(a),
    base: Math.round((u.z - u.alto / 2) * 100),
  }]))
  const tipo = tipoDe(e)
  const nichos = !!e.distribucion?.nichos
  const tramos = !!e.distribucion?.tramos && e.distribucion.tramos.length > 1
  const doble = !!accesoDe(e)
  const visibles = lugares.filter(l => !doble || seVeDesde(l, lado))
  const espejo = lado === 'B' ? -1 : 1

  const nombreFila = (l: Lugar, base: number) =>
    nichos ? `A ${verCantidad(base)} cm de la base` : `${tipo === 'Rack' ? 'Nivel' : 'Fila'} ${l.nivel}`
  const nombreLugar = (l: Lugar) => {
    if (l.dentroDe) return l.ubicacion.descripcion
    const p = (l.posicion ?? 1) % 100
    const base = nichos ? 'Nicho' : tipo === 'Cajones' ? `Cajón ${p}` : tipo === 'Modular' ? `Nicho ${p}` : `Espacio ${p}`
    return doble && l.cara === 'AB' ? `${base} · A y B` : doble ? `${base} · cara ${l.cara}` : base
  }

  const porSeccion = new Map<number, Lugar[]>()
  for (const l of visibles) {
    const s = tramos ? Math.floor((l.posicion ?? 1) / 100) : 0
    porSeccion.set(s, [...(porSeccion.get(s) ?? []), l])
  }
  // Mirando desde B, el último tramo queda a la izquierda.
  const ordenSecciones = [...porSeccion.keys()].sort((x, y) => (x - y) * espejo)
  return ordenSecciones.map(s => {
    const filas = new Map<string, { orden: number; lugares: Lugar[] }>()
    for (const l of porSeccion.get(s)!) {
      const g = geometria.get(l.dentroDe ?? l.ubicacion.codigo)
      const base = g?.base ?? 0
      const clave = nichos ? `z${base}` : `n${l.nivel}`
      const fila = filas.get(clave) ?? { orden: nichos ? base : l.nivel ?? 0, lugares: [] }
      fila.lugares.push(l)
      filas.set(clave, fila)
    }
    return {
      titulo: tramos ? `Tramo ${s + 1}` : null,
      filas: [...filas.values()].sort((x, y) => y.orden - x.orden).map(f => ({
        titulo: nombreFila(f.lugares[0]!, f.orden),
        celdas: f.lugares
          .sort((x, y) => ((geometria.get(x.dentroDe ?? x.ubicacion.codigo)?.x ?? 0) - (geometria.get(y.dentroDe ?? y.ubicacion.codigo)?.x ?? 0)) * espejo
            || x.ubicacion.codigo.localeCompare(y.ubicacion.codigo))
          .map(l => ({ lugar: l, titulo: nombreLugar(l), detalle: resumenContenido(l.contenido), ocupada: l.contenido.length > 0 })),
      })),
    }
  })
}

/** El nombre del mueble para el encabezado del frente. */
export const nombreMueble = (e: Estanteria) => ficha(e).nombre
