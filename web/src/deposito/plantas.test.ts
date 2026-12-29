import {expect,it} from 'vitest'
import {niveles,type NivelPlano} from './plantas'
import type {Documento} from './modelo'

it('ordena la vista conjunta por elevación y separa establecimientos y planos vacíos',()=>{
  const planta=(id:string,elevacion:number,establecimiento='Principal'):NivelPlano=>({
    id,nombre:id,establecimiento,elevacion,orden:0,nivelFisico:0,funcionOperativa:null,conexionX:null,conexionY:null,
    documento:{plano:{}} as Documento
  })
  const lista=[planta('alta',4),planta('otra',3,'Sucursal'),planta('subsuelo',-3),planta('baja',0),
    {...planta('vacía',1),documento:{} as Documento}]
  expect(niveles(lista,'Principal').map(p=>p.id)).toEqual(['subsuelo','baja','alta'])
  expect(lista[0]?.id).toBe('alta')
})
