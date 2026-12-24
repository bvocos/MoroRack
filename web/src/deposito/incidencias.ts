import { codigoEstanteria, ubicacionesDe, type Documento, type Aviso } from './modelo'
import { huecos, problemasContenedores, type Destino, type Hueco } from './contenedores'
import { errorAcceso } from './acceso'
import { errorMesa } from './estaciones'
import { errorHuecos } from './perimetro'

export type Objetivo = { id: string; destino?: Destino; etiqueta?: string }
export type Incidencia = { texto: string; objetivos: Objetivo[]; aviso?: boolean }

export function incidencias(d: Documento, plano: Aviso[], internos: Incidencia[]) {
  const lista: Incidencia[] = plano.map(a => ({texto:a.texto, objetivos:a.ids.map(id => ({id}))}))
  lista.push(...internos)
  const agregar = (texto:string, id:string, aviso=false) => lista.push({texto, objetivos:[{id}], aviso})
  const error = errorHuecos(d.plano)
  if(error) lista.push({texto:error, objetivos:[]})
  const sectores = new Set(d.sectores.map(s => s.id))
  const espacios: Hueco[] = []
  const codigos = new Map<string, {grupo:string; objetivo:Objetivo; original:string}[]>()
  function registrar(codigo:string, grupo:string, objetivo:Objetivo) {
    const clave = codigo?.trim().toUpperCase()
    if(!clave) {
      lista.push({texto:'Ubicación sin código identificador.', objetivos:[objetivo]})
      return
    }
    if(!codigos.has(clave)) codigos.set(clave,[])
    codigos.get(clave)!.push({grupo,objetivo,original:codigo})
  }
  for(const z of d.zonas) registrar(z.codigo,'zona',{id:z.id})
  for(const e of d.estanterias) {
    const codigo = codigoEstanteria(e)
    if(!e.sectorId) agregar(codigo+' sin sector asignado.',e.id,true)
    else if(!sectores.has(e.sectorId)) agregar(codigo+' apunta a un sector inexistente.',e.id)
    const problema = errorAcceso(e) || errorMesa(e)
    if(problema) agregar(codigo+' · '+problema,e.id)
    const ubicaciones = huecos(e)
    if(ubicaciones.length && ![e.pasillo,e.numero].every(v=>Number.isInteger(v) && v>0))
      agregar(codigo+' · Ubicaciones sin pasillo o número válido.',e.id)
    if(ubicaciones.length !== ubicacionesDe(e)) agregar(codigo+' tiene una cantidad de ubicaciones inconsistente.',e.id)
    for(const h of ubicaciones) {
      espacios.push(h)
      registrar(h.codigo,'nicho',{id:e.id,destino:h.destino,etiqueta:h.codigo})
    }
  }
  for(const c of d.contenedores ?? []) {
    if(c.codigo?.trim()) registrar(c.codigo,'contenedor',{id:c.destino?.estanteriaId ?? '',destino:c.destino ?? undefined,etiqueta:c.codigo})
  }
  for(const [codigo,items] of codigos) {
    if(items.length < 2) continue
    // El modelo ya informa zonas repetidas y muebles con la misma numeración.
    const grupos = new Set(items.map(i => i.grupo))
    if(grupos.size === 1 && new Set(items.map(i=>i.original)).size === 1) {
      if(!grupos.has('nicho') || new Set(items.map(i=>i.objetivo.id)).size === items.length) continue
    }
    lista.push({texto:'Código de ubicación repetido · '+codigo,objetivos:items.map(i=>i.objetivo)})
  }
  for(const {texto,afectados} of problemasContenedores(d.contenedores ?? [],espacios)) {
    lista.push({
      texto:afectados.map(c=>c.codigo?.trim() || 'Contenedor sin código').join(' / ')+' · '+texto,
      objetivos:afectados.map(c=>({id:c.destino?.estanteriaId ?? '',destino:c.destino ?? undefined,etiqueta:c.codigo})),
    })
  }
  return lista
}
