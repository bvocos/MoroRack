<script setup lang="ts">
import { computed, defineAsyncComponent, nextTick, onMounted, ref, watch } from 'vue'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import { http, mensajeError } from '@/shared/api/httpClient'
import { baja, niveles, plantaActual, type Planta, type NivelPlano } from './plantas'
const Vista3D=defineAsyncComponent(()=>import('./Vista3D.vue'))
const props=defineProps<{editar:boolean; pendiente:boolean; cargando:boolean}>()
const selector = ref<HTMLSelectElement>()
const claveFoco = 'mororack.deposito.focoPlanta'
const emit=defineEmits<{lista:[boolean,string]}>()
const administrar=ref(false)
const lista=ref<Planta[]>([])
const actual=computed(()=>lista.value.find(x=>x.id===plantaActual()))
const form=ref<Planta>()
const error=ref('')
const ocupado=ref(false)
const vistas=ref<NivelPlano[]>([])
const url='/deposito/plantas'
async function ejecutar(fn:()=>Promise<void>){
  if(ocupado.value)return
  ocupado.value=true
  error.value=''
  try{await fn()}catch(e){
    const r=(e as {response?:{status:number;data?:{mensaje?:string}}}).response
    error.value=r?.data?.mensaje || (r?.status===404?'La API no encuentra la planta o el servicio de plantas. Revisá la versión del servidor.':
      r?.status===401?'La sesión venció. Volvé a iniciar sesión.':
      r && r.status>=500?'Error del servidor al consultar plantas. Revisá la conexión y las migraciones de la base.':mensajeError(e))
  }finally{ocupado.value=false}
}
async function cargar(){
  const {data}=await http.get<Planta[]>(url)
  lista.value=Array.isArray(data)?data:[]
  emit('lista',!!actual.value,actual.value?actual.value.establecimiento+' · '+actual.value.nombre:'')
  if(!actual.value)error.value=lista.value.length?'La planta seleccionada ya no está disponible. Elegí otra.':'No hay plantas disponibles. Revisá la migración del plano.'
}
function nueva(){
  const base=actual.value
  if(!base)return
  form.value={...base,id:'',nombre:'',orden:base.orden+1,nivelFisico:base.nivelFisico+1,funcionOperativa:null,
    elevacion:base.elevacion+3,conexionX:null,conexionY:null}
}
onMounted(()=>ejecutar(cargar))
// Cambiar de planta recarga la página. Recuperar el foco una sola vez, sin
// interrumpir a quien ya empezó a usar otro control durante la carga.
watch([ocupado, () => props.cargando], async ([esperando, cargando]) => {
  if (esperando || cargando) return
  // Esperar el v-show del encabezado y el montaje del botón móvil.
  await nextTick()
  try {
    const destino = sessionStorage.getItem(claveFoco)
    sessionStorage.removeItem(claveFoco)
    if (destino !== plantaActual() || document.activeElement !== document.body) return
    const control = selector.value?.getClientRects().length ? selector.value : document.getElementById('boton-opciones-movil')
    control?.focus({ preventScroll: true })
  } catch { /* Puede estar deshabilitado el almacenamiento de sesión. */ }
}, { flush: 'post' })
function cambiar(id:string){
  try { sessionStorage.setItem(claveFoco, id) } catch { /* La navegación sigue disponible. */ }
  const ruta=new URL(location.href)
  ruta.searchParams.set('plantaId',id)
  location.assign(ruta)
}
function guardar(){
  const p=form.value!
  void ejecutar(async()=>{
    if(p.id){await http.put(url+'/'+p.id,p);await cargar();form.value=undefined}
    else cambiar((await http.post(url,p)).data.id)
  })
}
function quitar(){
  if(!actual.value || !confirm('¿Eliminar esta planta y su plano?'))return
  void ejecutar(async()=>{await http.delete(url+'/'+actual.value!.id);cambiar(baja)})
}
function conjunta(){
  void ejecutar(async()=>{
    const sitio=actual.value!.establecimiento
    const planos=await Promise.all(lista.value.filter(p=>p.establecimiento===sitio).map(async p=>({
      ...p,documento:(await http.get('/deposito',{params:{plantaId:p.id}})).data
    })))
    vistas.value=niveles(planos,sitio)
    if(!vistas.value.length)error.value='Guardá al menos un plano para visualizar el conjunto.'
  })
}
</script>
<template>
  <div class="plantas">
    <select ref="selector" aria-label="Planta del plano" :value="actual?.id" :disabled="pendiente||ocupado" @change="cambiar(($event.target as HTMLSelectElement).value)">
      <option v-if="!actual" disabled value="">{{ocupado?'Cargando plantas…':'Seleccioná una planta'}}</option>
      <option v-for="p in lista" :key="p.id" :value="p.id">{{p.establecimiento}} · {{p.nombre}} · Nivel {{p.nivelFisico}} ({{p.elevacion}} m) {{p.funcionOperativa}}</option>
    </select>
    <Button v-if="editar" size="small" label="Administrar plantas" icon="pi pi-cog" :disabled="!actual||pendiente||ocupado" @click="administrar=true"/>
    <Dialog v-model:visible="administrar" modal header="Administrar plantas" :style="{width:'min(94vw,28rem)'}">
      <div v-if="actual" class="acciones">
        <strong>{{actual.establecimiento}} · {{actual.nombre}}</strong>
        <Button label="Nueva planta" :disabled="ocupado" @click="nueva"/>
        <Button label="Editar planta" severity="secondary" :disabled="ocupado" @click="form={...actual}"/>
        <Button label="Eliminar planta" severity="danger" :disabled="actual.id===baja||ocupado" @click="quitar"/>
        <small v-if="actual.id===baja">La planta inicial está protegida.</small>
        <small v-if="error && !form" role="alert">{{error}}</small>
        <Button v-if="error && !form" label="Reintentar" text @click="ejecutar(cargar)"/>
      </div>
    </Dialog>
    <Button v-if="actual && lista.length>1" size="small" text label="3D conjunto" :disabled="pendiente||ocupado" @click="conjunta"/>
    <template v-if="error && !administrar">
      <small role="alert">{{error}}</small>
      <Button size="small" label="Reintentar" @click="ejecutar(cargar)"/>
    </template>
    <Dialog modal :visible="!!form" header="Configuración de planta" @update:visible="form=undefined">
      <form v-if="form" @submit.prevent="guardar">
        <label>Establecimiento<input v-model.trim="form.establecimiento" :disabled="!!form.id" required maxlength="80"/></label>
        <label>Nombre de planta<input v-model.trim="form.nombre" required maxlength="80"/></label>
        <label>Nivel físico<input v-model.number="form.nivelFisico" type="number" step="1" required/></label>
        <label>Función operativa<input v-model.trim="form.funcionOperativa" maxlength="100"/></label>
        <label>Orden<input v-model.number="form.orden" type="number" required/></label>
        <label>Elevación (m)<input v-model.number="form.elevacion" type="number" step="any" required/></label>
        <small>Conexión opcional al nivel inferior (m)</small>
        <label v-for="k in (['conexionX','conexionY'] as const)" :key="k">{{k.slice(-1)}}
          <input type="number" min="0" step="any" :value="form[k]" @input="form[k]=($event.target as HTMLInputElement).valueAsNumber || (($event.target as HTMLInputElement).value ? 0 : null)"/>
        </label>
        <small v-if="error" role="alert">{{error}}</small>
        <Button type="submit" label="Guardar planta" :disabled="ocupado"/>
      </form>
    </Dialog>
    <Dialog modal :visible="!!vistas.length" header="Plantas del establecimiento" :style="{width:'95vw'}" @update:visible="vistas=[]">
      <span v-for="p in vistas" :key="p.id">{{p.nombre}} · {{p.elevacion}} m　</span>
      <Vista3D v-if="vistas[0]" :documento="vistas[0].documento" :niveles="vistas" style="height:68dvh"/>
    </Dialog>
  </div>
</template>
<style scoped>
.plantas{display:flex;flex-wrap:wrap;align-items:center;gap:.25rem}
form,label,.acciones{display:grid;gap:.45rem}
input,select{font:inherit;max-width:75vw;padding:.45rem;border:1px solid #ccc;border-radius:6px}
</style>
