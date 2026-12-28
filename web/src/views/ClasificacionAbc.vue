<script setup lang="ts">
import {onMounted,ref} from 'vue'
import Button from 'primevue/button'
import {http,mensajeError} from '@/shared/api/httpClient'
import {verCantidad} from '@/stock'

defineProps<{gestiona:boolean}>()
interface Plan {
  dias:number; metrica:string; minimo:number; hastaA:number; hastaB:number
  cadaDias:number; calculado:string|null; version:number
}
interface Fila {
  id:string; sku:string; nombre:string; salidas:number; unidades:number
  clase:string|null; efectiva:string|null; excepcion:string|null; motivo:string|null
}
const url='/stock/abc'
const plan=ref<Plan>(), vigente=ref<Plan>()
const nivel=ref('Variante'),clase=ref(''),buscar=ref(''),pagina=ref(0)
const filas=ref<Fila[]>([]),total=ref(0),ocupado=ref(false),error=ref('')
const editando=ref(''),manual=ref(''),motivo=ref('')
async function consultar(accion='listar',pag=0){
  if(ocupado.value) return
  ocupado.value=true
  error.value=''
  try{
    if(accion==='calcular') await http.post(url+'/calcular',plan.value)
    if(accion==='guardar') await http.put(url+'/excepcion',{
      id:editando.value,clase:manual.value||null,motivo:motivo.value,version:vigente.value?.version
    })
    const {data}=await http.get<{lista:Fila[];total:number;plan:Plan}>(url,{
      params:{nivel:nivel.value,clase:clase.value,buscar:buscar.value,pagina:pag}
    })
    filas.value=data.lista
    total.value=data.total
    pagina.value=pag
    vigente.value=data.plan
    plan.value={...data.plan}
    editando.value=''
  }catch(e){error.value=mensajeError(e)}
  finally{ocupado.value=false}
}
function editar(f:Fila){
  editando.value=f.id
  manual.value=f.excepcion??''
  motivo.value=''
}
onMounted(()=>consultar())
</script>

<template>
  <fieldset class="abc" :disabled="ocupado">
    <div v-if="error" role="alert">{{error}} <Button label="Actualizar" text @click="consultar()"/></div>
    <template v-if="vigente && plan">
      <b>{{vigente.calculado?'Calculado el '+new Date(vigente.calculado).toLocaleString():'Todavía sin cálculo'}}</b>
      <small>{{vigente.metrica}} en {{vigente.dias}} días · Mínimo {{vigente.minimo}} salidas ·
        {{vigente.cadaDias?'Cada '+vigente.cadaDias+' días':'Manual'}}</small>
      <details v-if="gestiona">
        <summary>Configurar y recalcular</summary>
        <form class="campos" @submit.prevent="consultar('calcular')">
          <label>Período (días)<input v-model.number="plan.dias" type="number" min="1" max="3650" required/></label>
          <label>Métrica<select v-model="plan.metrica"><option>Unidades</option><option>Salidas</option></select></label>
          <label>Umbral A (%)<input v-model.number="plan.hastaA" type="number" min="1" max="98" required/></label>
          <label>Umbral B acumulado (%)<input v-model.number="plan.hastaB" type="number" min="2" max="99" required/></label>
          <label>Salidas mínimas<input v-model.number="plan.minimo" type="number" min="1" max="10000" required/></label>
          <label>Repetir cada N días (0 manual)<input v-model.number="plan.cadaDias" type="number" min="0" max="365" required/></label>
          <small v-if="plan.hastaA>=plan.hastaB" role="alert">A debe ser menor que B.</small>
          <Button label="Guardar y recalcular" type="submit" :disabled="plan.hastaA>=plan.hastaB"/>
        </form>
      </details>
      <small>Se suman unidades retiradas y despachadas. Cada pedido cuenta una vez por SKU y por variante. Los empates conservan la misma clase.</small>
      <form class="campos" @submit.prevent="consultar()">
        <select v-model="nivel" aria-label="Nivel ABC" @change="consultar()"><option>Variante</option><option>SKU</option></select>
        <select v-model="clase" aria-label="Clase ABC" @change="consultar()">
          <option value="">Todas las clases</option>
          <option v-for="k in ['A','B','C','Sin historial','Manual']" :key="k">{{k}}</option>
        </select>
        <input v-model.trim="buscar" placeholder="SKU o producto" type="search"/>
        <Button type="submit" label="Filtrar"/>
      </form>
      <span role="status">{{ocupado?'Calculando…':total+' resultados'}}</span>
      <article v-for="f in filas" :key="f.id">
        <div><strong>{{f.efectiva??'Sin clase'}}</strong> <b>{{f.sku}}</b> · {{f.nombre}}</div>
        <span>{{verCantidad(f.unidades)}} {{f.unidades===1?'unidad':'unidades'}} · {{f.salidas}} {{f.salidas===1?'salida':'salidas'}}</span>
        <small v-if="!f.clase">Historial insuficiente</small>
        <small v-if="f.motivo">{{f.excepcion?'Excepción manual':'Heredada del SKU'}} · {{f.motivo}} · Calculada {{f.clase??'sin clase'}}</small>
        <Button v-if="gestiona && editando!==f.id" label="Excepción" text size="small" @click="editar(f)"/>
        <form v-if="gestiona && editando===f.id" class="campos" @submit.prevent="consultar('guardar',pagina)">
          <select v-model="manual" aria-label="Clase manual"><option value="">Automática</option><option>A</option><option>B</option><option>C</option></select>
          <input v-model.trim="motivo" maxlength="200" required placeholder="Motivo de la excepción"/>
          <Button type="submit" label="Aplicar excepción" :disabled="!motivo || manual===(f.excepcion??'')"/>
          <Button label="Cancelar" text @click="editando=''"/>
        </form>
      </article>
      <div v-if="total>40 || pagina>0">
        <Button label="Anterior" :disabled="pagina===0" @click="consultar('listar',pagina-1)"/>
        <Button label="Siguiente" :disabled="(pagina+1)*40>=total" @click="consultar('listar',pagina+1)"/>
      </div>
    </template>
  </fieldset>
</template>

<style scoped>
.abc,article,.campos {display:grid;gap:.6rem;min-width:0;grid-template-columns:minmax(0,1fr);overflow-wrap:anywhere}
.abc {border:0;margin:0;padding:0}
.campos {grid-template-columns:repeat(auto-fit,minmax(min(100%,11rem),1fr));align-items:end}
article {padding:.65rem;border:1px solid #cbd5e1;border-radius:.5rem}
strong {background:#fef3c7;color:#78350f;padding:.2rem .5rem;border-radius:.3rem}
summary {padding:.6rem 0;cursor:pointer}
input,select {width:100%;min-width:0;padding:.65rem;font-size:1rem;border:1px solid #cbd5e1;border-radius:.4rem}
[role=alert] {color:#992e13}
</style>
