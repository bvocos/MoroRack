<script setup lang="ts">
import {computed,onMounted,ref} from 'vue'
import Button from 'primevue/button'
import {sesion} from '@/sesion'
import {http,mensajeError} from '@/shared/api/httpClient'
import type {DetallePedido,ZonaDespacho} from '@/pedidos'

type Pedido=Pick<DetallePedido,'id'|'numero'|'estado'|'despacho'|'cancelado'>
const props=defineProps<{pedidos:Pedido[];individual?:boolean}>()
const emit=defineEmits<{actualizado:[pedido:DetallePedido];recargar:[]}>()
const puede=sesion.puede('pedidos.despachar')
const encargado=sesion.puede('pedidos.resolvercontrol')
const actual=computed(()=>props.individual?props.pedidos[0]:undefined)
const d=computed(()=>actual.value?.despacho)
const zonas=ref<ZonaDespacho[]>([])
const zona=ref(d.value?.zona?.id??'')
const lector=ref<HTMLInputElement>()
const codigo=ref('')
const transporte=ref('')
const seguimiento=ref('')
const motivo=ref('')
const error=ref('')
const aviso=ref('')
const ocupado=ref(false)
const lote=ref<{pedidoId:string;version:number;numero:number;codigos:string[]}[]>([])
onMounted(async()=>{
  if(!puede || !props.individual) return
  try {zonas.value=(await http.get('/pedidos/zonas-despacho')).data}
  catch(e){error.value=mensajeError(e)}
})
function leer(){
  const valor=codigo.value.trim().toUpperCase()
  if(!valor || ocupado.value) return
  codigo.value=''
  lector.value?.focus()
  aviso.value=''
  error.value=''
  const encontrados=props.pedidos.filter(p=>p.estado==='Controlado' && !p.cancelado && p.despacho &&
    (valor===String(p.numero) || valor==='#'+p.numero || p.despacho.pendientes.includes(valor)))
  const p=encontrados[0]
  if(encontrados.length!==1 || !p?.despacho){error.value='Código incorrecto, ambiguo o ya despachado.';return}
  if(p.despacho.incidenciaSalida){error.value='Resolvé la incidencia del pedido #'+p.numero;return}
  const anterior=lote.value.find(x=>x.pedidoId===p.id)
  const completo=!p.despacho.pendientes.includes(valor)
  if(anterior){
    if(anterior.version!==p.despacho.version || completo || anterior.codigos.some(c=>c===valor || c.startsWith('#'))){
      error.value='Lectura repetida o pedido actualizado. Revisá el lote.';return
    }
    anterior.codigos.push(valor)
  }else lote.value.push({pedidoId:p.id,numero:p.numero,version:p.despacho.version,codigos:[completo?'#'+p.numero:valor]})
}
async function enviar(accion:string,bulto?:string){
  if(ocupado.value) return
  const p=actual.value
  const pedidos=accion==='salida'?lote.value:p?.despacho?[{pedidoId:p.id,version:p.despacho.version,codigos:bulto?[bulto]:[]}]:[]
  if(!pedidos.length) return
  ocupado.value=true
  error.value=aviso.value=''
  try{
    const {data}=await http.post(p?'/pedidos/'+p.id+'/despachar':'/pedidos/despachar',{
      accion,pedidos,zonaId:zona.value||null,transportista:transporte.value,seguimiento:seguimiento.value,
      motivo:accion==='salida'||accion==='zona'?null:motivo.value
    })
    if(p) emit('actualizado',data)
    else {aviso.value='Salidas confirmadas de '+pedidos.length+' pedidos.';emit('recargar')}
    motivo.value=seguimiento.value=codigo.value=''
    lote.value=[]
  }catch(e){
    error.value=mensajeError(e)
    emit('recargar')
  }finally{ocupado.value=false}
}
</script>

<template>
  <section class="salida" aria-label="Despacho">
    <strong v-if="d">{{ d.parcial?'Parcialmente despachado':d.pendientes.length?'Pendiente de despacho':'Despachado' }}</strong>
    <span v-if="d?.pendientes.length">{{d.zona?.nombre??'Sin zona asignada'}} · Pendientes {{d.pendientes.join(', ')}}</span>
    <strong v-if="d?.incidenciaSalida">Incidencia · {{d.incidenciaSalida}}</strong>
    <template v-if="puede && (!individual || (d?.pendientes.length && !actual?.cancelado))">
      <div v-if="individual" class="fila">
        <select v-model="zona" aria-label="Zona de despacho">
          <option value="">Zona de despacho</option>
          <option v-for="z in zonas" :key="z.id" :value="z.id">{{z.codigo}} · {{z.nombre}}</option>
        </select>
        <Button label="Asignar zona" :disabled="!zona || ocupado || !!lote.length" @click="enviar('zona')" />
      </div>
      <template v-if="!d?.incidenciaSalida">
        <div class="fila">
          <input ref="lector" v-model="codigo" aria-label="Escanear pedido o bulto" placeholder="Nº de pedido o bulto" autocomplete="off" :disabled="ocupado" @keydown.enter.prevent="leer"/>
          <Button label="Agregar" :disabled="ocupado" @click="leer"/>
        </div>
        <small>El número de pedido incluye todos sus bultos pendientes. Para salida parcial, escaneá cada bulto.</small>
        <div v-for="(x,i) in lote" :key="x.pedidoId" class="fila">
          <span>#{{x.numero}} · {{x.codigos[0]?.startsWith('#')?'Todos los pendientes':x.codigos.join(', ')}}</span>
          <Button label="Quitar" text :disabled="ocupado" @click="lote.splice(i,1)"/>
        </div>
        <input v-model.trim="transporte" maxlength="100" placeholder="Transportista o retiro" aria-label="Transportista"/>
        <input v-model.trim="seguimiento" maxlength="150" placeholder="Seguimiento opcional del lote" aria-label="Seguimiento"/>
        <Button label="Confirmar salida física" icon="pi pi-send" :disabled="ocupado || !!codigo.trim() || !lote.length || !transporte" @click="enviar('salida')"/>
      </template>
    </template>
    <p v-if="error" role="alert">{{error}}</p>
    <p v-if="aviso" role="status">{{aviso}}</p>
    <template v-if="d">
      <div v-for="(s,b) in d.salidas" :key="b">
        <b>{{b}}</b> · {{s.transportista}} {{s.seguimiento}} · {{s.responsable}} · {{new Date(s.fecha).toLocaleString()}}
      </div>
      <details v-if="puede">
        <summary>Incidencias y anulaciones</summary>
        <input v-model.trim="motivo" aria-label="Motivo" maxlength="300" placeholder="Motivo obligatorio"/>
        <Button v-if="!d.incidenciaSalida" label="Registrar incidencia" :disabled="ocupado || !motivo" @click="enviar('incidencia')"/>
        <Button v-else-if="encargado" label="Resolver incidencia" :disabled="ocupado || !motivo" @click="enviar('resolver')"/>
        <template v-if="encargado">
          <Button v-for="b in Object.keys(d.salidas)" :key="b" severity="warn" :label="'Anular salida de '+b" :disabled="ocupado || !motivo" @click="enviar('anular',b)"/>
        </template>
      </details>
      <details v-if="d.historialSalida.length">
        <summary>Historial de despacho</summary>
        <p v-for="(h,i) in d.historialSalida" :key="i">{{new Date(h.fecha).toLocaleString()}} · {{h.responsable}} · {{h.accion}} {{h.zona?.nombre}} {{h.bultos.join(', ')}} {{h.salida?.transportista}} {{h.salida?.seguimiento}} {{h.motivo}}</p>
      </details>
    </template>
  </section>
</template>

<style scoped>
.salida {display:grid;gap:.6rem;padding:1rem;background:white;border-radius:.6rem;margin-block:.8rem;overflow-wrap:anywhere;grid-template-columns:minmax(0,1fr)}
.fila {display:flex;flex-wrap:wrap;align-items:center;gap:.4rem}
.fila>:first-child {flex:1 1 12rem}
input,select {width:100%;min-width:0;font-size:1rem;padding:.7rem;border:1px solid #cbd5e1;border-radius:.4rem}
summary {cursor:pointer;padding:.5rem 0}
details>* {margin-block:.3rem}
[role=alert] {color:#992e13}
</style>
