import { area, MAXIMO_PUNTOS, redondear } from './contorno'
import type { Punto } from './modelo'

type Par = [number, string]
type Trazo = { capa: string; puntos: Punto[]; tipo: string }
const unidades: Record<number, [string, number]> = {
  1: ['pulgadas', .0254], 2: ['pies', .3048], 4: ['mm', .001], 5: ['cm', .01],
  6: ['m', 1], 7: ['km', 1000], 10: ['yardas', .9144], 14: ['dm', .1],
}
function valor(datos: Par[], codigo: number) {
  return datos.find(([c]) => c === codigo)?.[1]
}
function vertices(datos: Par[]) {
  const puntos: Punto[] = []
  for (const [c,v] of datos) {
    if (c === 10) puntos.push({ x: v ? Number(v) : NaN, y: NaN })
    if (c === 20 && puntos.length && v) puntos[puntos.length - 1]!.y = -Number(v)
  }
  return puntos
}
const clave = (p: Punto) => p.x + ',' + p.y

export function leerDxf(texto: string) {
  if (texto.includes('\0') || texto.startsWith('AutoCAD Binary')) throw new Error('Exportá el DXF como texto ASCII.')
  const lineas = texto.trimEnd().split(/\r\n?|\n/)
  const registros: Par[][] = []
  let unidad = 0
  let seccion = ''
  let actual: Par[] = []
  for (let i = 0; i < lineas.length; i += 2) {
    const codigo = lineas[i]!.trim()
    const v = lineas[i+1]?.trim()
    if (!/^\d+$/.test(codigo) || v === undefined) throw new Error('DXF incompleto o inválido.')
    const c = Number(codigo)
    if (c === 0) {
      if (v === 'ENDSEC') seccion = ''
      actual = []
      if (seccion === 'ENTITIES') registros.push(actual)
    }
    if (c === 2 && actual[0]?.[1] === 'SECTION') seccion = v
    if (c === 70 && seccion === 'HEADER' && actual[actual.length-1]?.[1] === '$INSUNITS') unidad = Number(v)
    actual.push([c,v])
  }
  const trazos: Trazo[] = []
  for (let i = 0; i < registros.length; i++) {
    const datos = registros[i]!
    const tipo = datos[0]![1]
    const capa = valor(datos,8) || '0'
    const flags = Number(valor(datos,70) ?? 0)
    let puntos = vertices(datos)
    let valido = true
    const incompatible = ([c,v]: Par) =>
      ([42,210,220].includes(c) && Number(v) !== 0) || (c === 230 && Number(v) !== 1)
    if (tipo === 'LINE') {
      puntos.push({ x: Number(valor(datos,11) || NaN), y: -Number(valor(datos,21) || NaN) })
      valido = Number(valor(datos,30) ?? 0) === Number(valor(datos,31) ?? 0)
    } else if (tipo === 'POLYLINE') {
      puntos = []
      valido = !(flags & 126)
      while (registros[i+1]?.[0]?.[1] === 'VERTEX') {
        const vertice = registros[++i]!
        if (vertice.some(incompatible)) valido = false
        puntos.push(...vertices(vertice))
      }
      if (registros[i+1]?.[0]?.[1] === 'SEQEND') i++
      else valido = false
    } else valido = tipo === 'LWPOLYLINE' && Number(valor(datos,90) ?? puntos.length) === puntos.length
    if (valor(datos,67) === '1') continue
    if (!valido || datos.some(incompatible) || puntos.length < 2 || puntos.some(p => !Number.isFinite(p.x) || !Number.isFinite(p.y))) puntos = []
    if (tipo !== 'LINE' && (flags & 1) && puntos.length && clave(puntos[0]!) !== clave(puntos[puntos.length-1]!)) puntos.push(puntos[0]!)
    trazos.push({ tipo, capa, puntos })
  }
  if (!trazos.length) throw new Error('No hay entidades en el espacio modelo del DXF.')
  return { unidad: unidades[unidad], trazos, capas: [...new Set(trazos.map(t => t.capa))] }
}

export function contornosDxf(trazos: Trazo[], capas: string[]) {
  const visibles = new Set(capas)
  const omitidos = new Set<string>()
  const anillos: Punto[][] = []
  const extremos = new Map<string, Punto[][]>()
  const pendientes = new Set<Punto[]>()
  for (const {capa,puntos,tipo} of trazos) {
    if (!visibles.has(capa)) continue
    if (!puntos.length) { omitidos.add(tipo); continue }
    const lados = [clave(puntos[0]!), clave(puntos[puntos.length-1]!)]
    if (lados[0] === lados[1]) { anillos.push(puntos.slice(0,-1)); continue }
    pendientes.add(puntos)
    for (const k of lados) {
      if (!extremos.has(k)) extremos.set(k,[])
      extremos.get(k)!.push(puntos)
    }
  }
  // Unir solo extremos inequívocos, aun si se dibujaron en sentido inverso.
  let abiertos = 0
  for (const inicio of pendientes) {
    pendientes.delete(inicio)
    const camino = inicio.slice()
    const origen = clave(camino[0]!)
    let fin = clave(camino[camino.length-1]!)
    while (fin !== origen) {
      const vecinos = extremos.get(fin)!
      const otro = vecinos.length === 2 && vecinos.find(v => pendientes.has(v))
      if (!otro) break
      pendientes.delete(otro)
      const orden = clave(otro[0]!) === fin ? otro : otro.slice().reverse()
      for (let j = 1; j < orden.length; j++) camino.push(orden[j]!)
      fin = clave(camino[camino.length-1]!)
    }
    if (fin === origen && extremos.get(origen)!.length === 2) anillos.push(camino.slice(0,-1))
    else abiertos++
  }
  const compatibles = anillos.filter(p => p.length <= MAXIMO_PUNTOS)
  if (compatibles.length !== anillos.length) omitidos.add('contornos de más de ' + MAXIMO_PUNTOS + ' puntos')
  const figuras = compatibles.map(p => ({p, a: Math.abs(area(p))})).filter(f => f.a > 0 && Number.isFinite(f.a))
  return { figuras: figuras.sort((a,b) => b.a-a.a).map(f => f.p), abiertos, degenerados: compatibles.length - figuras.length, omitidos: [...omitidos] }
}

export function calibrarDxf(exterior: Punto[], interiores: Punto[][], factor: number) {
  const x0 = exterior.reduce((m,p) => Math.min(m,p.x), Infinity)
  const y0 = exterior.reduce((m,p) => Math.min(m,p.y), Infinity)
  const convertir = (ps: Punto[]) => ps.map(p => ({ x: redondear((p.x-x0)*factor), y: redondear((p.y-y0)*factor) }))
  return { contorno: convertir(exterior), exclusiones: interiores.map(convertir) }
}
