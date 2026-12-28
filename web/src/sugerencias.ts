import { unidadesEn } from './deposito/capacidad'
import { informe, type Espacio, type Inventario } from './deposito/ocupacion'
import type { Documento } from './deposito/modelo'
import type { ArticuloStock } from './stock'

type Producto = Pick<ArticuloStock,'id'|'codigo'|'marcaLocal'|'categoriaLocal'> & {
  ubicacionFijaId:string|null; activo:boolean; noSeGuarda:boolean
}
export type DatosGuardar = Omit<Inventario,"ubicaciones"> & {
  abc?:Record<string,string|null>
  documento:Documento
  reservadas:string[]
  productos:Producto[]
  ubicaciones:(Inventario['ubicaciones'][number] & {codigo:string;sectorId:string|null})[]
}
export const prioridades = { variante:100, producto:50, fija:40, sector:20, marca:10, categoría:8, capacidad:25, vacía:4, ABC:6 }
export type Pesos = typeof prioridades
export interface Opcion { id:string; codigo:string; puntos:number; motivos:string[]; desconocida:boolean }

export function sugerir(datos:DatosGuardar,id:string,cantidad:number,sector:string,pesos:Pesos):Opcion[] {
  const productos=new Map(datos.productos.map(p=>[p.id,p]))
  const p=productos.get(id)
  if(!p?.activo || p.noSeGuarda || !(cantidad>0) || !Number.isFinite(cantidad)) return []
  const medidas=datos.medidas.find(m=>m.id===id && m.origen!=='Desconocida')
  const codigos=new Map(datos.ubicaciones.map(u=>[u.id,u.codigo]))
  const excluidas=new Set([...datos.reservadas,...datos.fijas])
  const opciones:Opcion[]=[]
  const sectores=new Set<string>()
  const candidatos:Espacio[]=[]
  informe(datos.documento,datos,lugar=>{
    if(lugar.sector && (lugar.id===p.ubicacionFijaId || lugar.contenido.some(s=>productos.get(s.articuloId)?.codigo===p.codigo)))
      sectores.add(lugar.sector)
    candidatos.push(lugar)
  })
  for(const l of candidatos) {
    const codigo=codigos.get(l.id)
    if(!codigo || excluidas.has(l.id) || excluidas.has(l.padre) || (sector && l.sector!==sector)) continue
    const {indicador:i,contenido,medidas:u}=l
    if(i.ocupada>=i.util || contenido.some(s=>s.cantidad<=0)) continue
    const {ancho,alto,fondo,giro,capas}=medidas??{}
    const cabe=(a?:number|null,f?:number|null)=>(!a || a<=u.ancho) && (!f || f<=u.fondo)
    if((alto && alto>u.alto) || (!cabe(ancho,fondo) && !(giro && cabe(fondo,ancho)))) continue
    const mismas=contenido.find(s=>s.articuloId===id)?.cantidad??0
    let capacidad='Capacidad desconocida'
    const desconocida=!!i.incompletas || !ancho || !alto || !fondo
    if(ancho && alto && fondo) {
      const max=unidadesEn(u,ancho,fondo,alto,!!giro,capas??1)
      const volumen=ancho*alto*fondo*cantidad/1e6
      if(max<mismas+cantidad || volumen>i.util-i.ocupada+1e-12) continue
      if(!desconocida) {
        capacidad=contenido.every(s=>s.articuloId===id)
          ? 'Hasta '+(max-mismas)+' uds. estimadas'
          : 'Volumen suficiente · verificar distribución'
        if(i.estimadas || medidas?.origen==='Estimada') capacidad+=' · medidas estimadas'
      }
    }
    const motivos:string[]=[]
    let puntos=0
    function sumar(k:keyof Pesos,texto:string) {
      if(pesos[k]>0) { puntos+=pesos[k]; motivos.push(texto) }
    }
    const vecinos=contenido.map(s=>productos.get(s.articuloId))
    if(mismas) sumar('variante','Misma variante')
    else if(vecinos.some(v=>v?.codigo===p.codigo)) sumar('producto','Mismo producto')
    if(l.id===p.ubicacionFijaId) sumar('fija','Ubicación fija')
    if(l.sector && (sector || sectores.has(l.sector))) sumar('sector','Sector del producto o seleccionado')
    if(p.marcaLocal && vecinos.some(v=>v?.marcaLocal===p.marcaLocal)) sumar('marca','Misma marca')
    if(p.categoriaLocal && vecinos.some(v=>v?.categoriaLocal===p.categoriaLocal)) sumar('categoría','Misma categoría')
    const clase=datos.abc?.[id]
    if(clase && contenido.some(s=>s.articuloId!==id && datos.abc?.[s.articuloId]===clase))
      sumar('ABC','Comparte rotación '+clase)
    if(!contenido.length) sumar('vacía','Vacía')
    if(!desconocida) puntos+=pesos.capacidad
    motivos.push(capacidad)
    opciones.push({id:l.id,codigo,puntos,motivos,desconocida})
  }
  return opciones.sort((a,b)=>b.puntos-a.puntos || a.codigo.localeCompare(b.codigo,'es',{numeric:true}))
}
