<script setup lang="ts">
import {computed, ref, shallowRef, watch} from 'vue'
import {http} from '@/shared/api/httpClient'
import {prioridades,sugerir,type DatosGuardar,type Pesos} from '@/sugerencias'

const props=defineProps<{plantaId:string; producto:string; cantidad:number; sector:string; bloqueado:boolean; revision:number}>()
const emit=defineEmits<{elegir:[id:string]; marcar:[codigo:string]; plano:[datos:DatosGuardar]}>()
const clave='mororack.guardar.prioridades'
const pesos=ref<Pesos>({...prioridades})
const criterios=Object.keys(prioridades) as (keyof Pesos)[]
try {
  const guardados=JSON.parse(localStorage.getItem(clave)??'{}')
  for(const k of criterios) if(Number.isInteger(guardados[k]) && guardados[k]>=0 && guardados[k]<=100)
    pesos.value[k]=guardados[k]
} catch { /* Preferencias locales opcionales. */ }
watch(pesos,p=>localStorage.setItem(clave,JSON.stringify(p)),{deep:true})
const datos=shallowRef<DatosGuardar>()
const error=ref(false)
watch(()=>[props.plantaId,props.producto,props.revision],async (_,__,limpiar)=>{
  const controller=new AbortController()
  limpiar(()=>controller.abort())
  datos.value=undefined
  error.value=false
  try {
    const {data}=await http.get<DatosGuardar>('/stock/plano',{params:{plantaId:props.plantaId,articuloId:props.producto},signal:controller.signal})
    if(controller.signal.aborted) return
    datos.value=data
    emit('plano',data)
  } catch { if(!controller.signal.aborted) error.value=true }
},{immediate:true})
const opciones=computed(()=>datos.value?sugerir(datos.value,props.producto,props.cantidad,props.sector,pesos.value).slice(0,4):[])
watch(opciones,lista=>emit('marcar',lista[0]?.codigo??''),{immediate:true})
</script>

<template>
  <aside aria-label="Sugerencias para guardar">
    <details>
      <summary>Prioridades de almacenamiento</summary>
      <small>Más puntos dan más prioridad. Cero desactiva el criterio en este equipo.</small>
      <div class="pesos">
        <label v-for="k in criterios" :key="k">{{ k }} {{ pesos[k] }}
          <input v-model.number="pesos[k]" type="range" min="0" max="100" />
        </label>
      </div>
      <button type="button" @click="pesos={...prioridades}">Restablecer</button>
    </details>
    <small v-if="error">Sin sugerencias por ahora. Podés elegir manualmente.</small>
    <small v-else-if="!datos">Consultando ubicaciones…</small>
    <small v-else-if="!opciones.length">Sin sugerencias para esta cantidad y sector.</small>
    <template v-else>
      <small>Verificá el espacio físico antes de guardar. También podés elegir otra ubicación.</small>
      <button v-for="(o,i) in opciones" :key="o.id" type="button" :disabled="bloqueado"
        @mousedown.prevent @click="emit('elegir',o.id)">
        <strong>{{ i===0?'Recomendada · ':'' }}{{ o.codigo }}</strong>
        <small>{{ o.motivos.join(' · ') }}</small>
      </button>
    </template>
  </aside>
</template>

<style scoped>
aside,.pesos { display:grid;gap:.45rem;margin-block:.5rem }
.pesos {grid-template-columns:repeat(auto-fit,minmax(8rem,1fr))}
input {width:100%}
button,summary {cursor:pointer;font:inherit;color:inherit}
button {text-align:left;background:white;border:1px solid #cbd5e1;border-radius:.45rem;padding:.6rem}
aside>button:first-of-type {border-left:4px solid #b45309}
small {display:block}
</style>
