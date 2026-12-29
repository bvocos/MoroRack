import type { Documento } from './modelo'

export const baja = 'de905170-0000-0000-0000-000000000001'
export interface Planta {
  id:string
  establecimiento:string
  nombre:string
  nivelFisico:number
  funcionOperativa:string|null
  orden:number
  elevacion:number
  conexionX:number|null
  conexionY:number|null
}
export type NivelPlano = Planta & { documento:Documento }
export function niveles(planos:NivelPlano[], establecimiento:string) {
  return planos.filter(p=>p.establecimiento===establecimiento && p.documento?.plano)
    .sort((a,b)=>a.elevacion-b.elevacion || a.orden-b.orden)
}
export function plantaActual() {
  return new URLSearchParams(location.search).get('plantaId') || baja
}
