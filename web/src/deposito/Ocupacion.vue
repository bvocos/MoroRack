<script setup lang="ts">
import { plantaActual } from '@/deposito/plantas'
import { computed, onBeforeUnmount, onMounted, ref, shallowRef, watch } from 'vue'
import { http, mensajeError } from '@/shared/api/httpClient'
import { informe, leyenda, estado, type Inventario, type Medidas, type Indicador } from './ocupacion'
import type { Documento } from './modelo'

const props=defineProps<{documento:Documento;version:number;seleccion:string|null;configurar:boolean}>()
const emit=defineEmits<{colores:[mapa:Map<string,string>|undefined]; usar:[medidas:Medidas]}>()
const datos=shallowRef<Inventario>()
const error=ref('')
const mapa=ref(true)
const resumen=computed(()=>datos.value && datos.value.version===props.version ? informe(props.documento,datos.value):null)
watch(()=>mapa.value?resumen.value?.colores:undefined,c=>emit('colores',c),{immediate:true})
let solicitud=0
let reloj:number
const seleccionado=ref('')
async function consultar() {
  const turno=++solicitud
  try {
    const r=await http.get<Inventario>('/deposito/ocupacion',{params:{plantaId:plantaActual(),articuloId:seleccionado.value||undefined}})
    if(turno!==solicitud) return
    datos.value=r.data
    error.value=r.data.version===props.version?'':'Cambió el plano guardado. Recargá para actualizar los saldos.'
    return r.data
  } catch(e) {
    if(turno===solicitud) { datos.value=undefined; error.value=mensajeError(e) }
  }
}
const actualizar=()=>{if(!document.hidden) void consultar()}
watch(()=>props.version,consultar)
onMounted(()=>{
  void consultar()
  reloj=window.setInterval(actualizar,30000)
  window.addEventListener('focus',actualizar)
})
onBeforeUnmount(()=>{
  solicitud++
  window.clearInterval(reloj)
  window.removeEventListener('focus',actualizar)
  emit('colores',undefined)
})

const ruta=ref<string[]>([])
watch([()=>props.seleccion,()=>!!resumen.value],([id])=>{
  const e=props.documento.estanterias.find(p=>p.id===id)
  ruta.value=e && resumen.value?.muebles.has(e.id)?[e.sectorId??'sin-sector',e.id]:[]
},{immediate:true})
const filas=computed(()=>{
  const r=resumen.value
  if(!r) return []
  const lista=[r.total]
  let actual=r.total
  for(const id of ruta.value) {
    const siguiente=actual.hijos.get(id)??(actual===r.total?r.muebles.get(id):undefined)
    if(!siguiente) break
    lista.push(siguiente)
    actual=siguiente
  }
  return lista
})
const fmt=(v:number)=>v.toLocaleString('es-AR',{maximumSignificantDigits:5})
const porcentaje=(i:Indicador)=>i.incompletas||!i.util?'Sin determinar':fmt(100*i.ocupada/i.util)+' %'
function bajar(n:number,valor:string) {
  ruta.value=ruta.value.slice(0,n)
  if(valor) ruta.value.push(valor)
}
type Articulo={id:string;codigo:string;nombre:string;talle?:string;color?:string}
const codigo=ref('')
const articulos=ref<Articulo[]>([])
const aviso=ref('')
const vacia=():Medidas=>({ancho:null,alto:null,fondo:null,pesoKg:null,origen:'Desconocida',capas:null,giro:false})
const ficha=ref(vacia())
const lista=ref(false)
const campos={ancho:'Ancho (cm)',alto:'Alto (cm)',fondo:'Fondo (cm)',pesoKg:'Peso (kg)',capas:'Máx. capas'}
async function elegir() {
  lista.value=false
  aviso.value=''
  const inventario=await consultar()
  if(!inventario) return
  ficha.value={...(inventario.medidas.find(m=>m.id===seleccionado.value)??vacia())}
  lista.value=true
}
async function buscar() {
  aviso.value=''
  lista.value=false
  seleccionado.value=''
  articulos.value=[]
  try {
    const {data}=await http.get('/stock/lectura',{params:{codigo:codigo.value.trim()}})
    articulos.value=data.articulos??[]
    if(!articulos.value.length) { aviso.value='No se encontró un producto con ese código.'; return }
    seleccionado.value=articulos.value[0]!.id
    await elegir()
  } catch(e) { aviso.value=mensajeError(e) }
}
async function guardar() {
  try {
    const m=ficha.value
    const alguna=[m.ancho,m.alto,m.fondo].some(v=>v!==null)
    if(alguna && m.origen==='Desconocida') {aviso.value='Indicá si las medidas son medidas o estimadas.';return}
    if(!alguna) m.origen='Desconocida'
    await http.put('/deposito/medidas/'+seleccionado.value,m)
    aviso.value='Medidas guardadas.'
    await consultar()
  } catch(e) { aviso.value=mensajeError(e) }
}
</script>
<template>
  <section class="ocupacion">
    <div class="linea">
      <strong>Ocupación del mobiliario</strong>
      <label><input type="checkbox" v-model="mapa"> Colorear plano</label>
      <template v-if="mapa"><span v-for="([texto,color],k) in leyenda" :key="k"><i :style="{background:color}"></i>{{texto}}</span></template>
      <button type="button" @click="consultar">Actualizar saldos</button>
    </div>
    <p v-if="error" role="alert">{{error}}</p>
    <template v-else-if="resumen">
      <div class="tabla"><table>
        <thead><tr><th>Alcance</th><th>Huella m²</th><th>Físico m³</th><th>Útil m²</th><th>Útil m³</th><th>Asignado m³</th><th>Ubicaciones ocupadas</th><th>Ocupado conocido m³</th><th>Volumen ocupado</th><th>Disponible conocido m³</th></tr></thead>
        <tbody><tr v-for="(i,n) in filas" :key="n">
          <th><i :style="{background:leyenda[estado(i)][1]}"></i>{{i.nombre}}
            <select v-if="i.hijos.size" :aria-label="'Detalle de '+i.nombre" :value="ruta[n]??''" @change="bajar(n,($event.target as HTMLSelectElement).value)">
              <option value="">Ver detalle</option>
              <option v-for="[id,h] in i.hijos" :key="id" :value="id">{{h.nombre}}</option>
            </select>
          </th>
          <td>{{i.huella==null?'—':fmt(i.huella)}}</td><td>{{i.fisica==null?'—':fmt(i.fisica)}}</td>
          <td>{{fmt(i.superficie)}}</td><td>{{fmt(i.util)}}</td><td>{{fmt(i.asignada)}}</td>
          <td>{{i.ocupadas}} / {{i.ubicaciones}}</td>
          <td>{{i.estimadas?'≈ ':''}}{{i.incompletas?'≥ ':''}}{{fmt(i.ocupada)}}</td>
          <td>{{i.estimadas&&!i.incompletas?'≈ ':''}}{{porcentaje(i)}}</td>
          <td>{{i.estimadas?'≈ ':''}}{{i.incompletas===i.ubicaciones?'—':fmt(i.disponible)}}</td>
        </tr></tbody>
      </table></div>
      <p>Asignado = espacios con ubicación fija, tengan stock o no. El disponible incluye reservas vacías y excluye espacios con datos incompletos. El volumen no garantiza que una caja entre.</p>
      <p>Ubicaciones con datos incompletos o geometría inválida: {{resumen.total.incompletas}} · Con estimaciones: {{resumen.total.estimadas}} · Con saldo fuera del cálculo (zonas, piezas retiradas o fuera del plano): {{resumen.fuera}}.</p>
    </template>
    <details>
      <summary>Medidas por producto</summary>
      <div class="linea">
        <input id="oc-codigo" v-model="codigo" placeholder="Código o barras" @keydown.enter.prevent="buscar">
        <button type="button" @click="buscar">Buscar producto</button>
        <select v-if="articulos.length" v-model="seleccionado" aria-label="Variante" @change="elegir">
          <option v-for="a in articulos" :key="a.id" :value="a.id">{{a.codigo}} · {{a.nombre}} {{a.talle}} {{a.color}}</option>
        </select>
      </div>
      <div class="linea" v-if="lista">
        <fieldset :disabled="!configurar">
          <label>Origen<select id="oc-origen" v-model="ficha.origen"><option>Desconocida</option><option>Medida</option><option>Estimada</option></select></label>
          <label v-for="(nombre,k) in campos" :key="k">{{nombre}}
            <input :id="'oc-'+k" type="number" :step="k==='capas'?1:'any'" :value="ficha[k]??''" @input="ficha[k]=($event.target as HTMLInputElement).valueAsNumber || (($event.target as HTMLInputElement).value?0:null)">
          </label>
          <label><input type="checkbox" v-model="ficha.giro"> Permitir giro horizontal</label>
          <button type="button" v-if="configurar" @click="guardar">Guardar medidas</button>
        </fieldset>
        <button type="button" @click="emit('usar',ficha)">Usar en calculador</button>
      </div>
      <p>Sin límite de capas informado se calcula una sola. Las medidas se guardan por variante, independientemente del plano.</p>
      <p role="status">{{aviso}}</p>
    </details>
  </section>
</template>
<style scoped>
.ocupacion{padding:.8rem;background:white;border:1px solid #ddd6ca;border-radius:8px;font-size:.83rem}
.linea,fieldset{display:flex;flex-wrap:wrap;align-items:center;gap:.7rem;border:0;padding:0;margin:.35rem 0}
.tabla{overflow:auto}
table{width:100%;border-collapse:collapse;text-align:right;font-variant-numeric:tabular-nums}
th,td{padding:.42rem;border-bottom:1px solid #e4e6e8}
th:first-child{text-align:left;white-space:nowrap}
i{display:inline-block;width:.7rem;height:.7rem;border-radius:50%;margin-right:.25rem}
button,select,input{padding:.32rem;border:1px solid #c9d6de;background:white;border-radius:5px;color:inherit}
input[type=number]{width:6rem;display:block}
button,summary{cursor:pointer;font-weight:600}
select{max-width:16rem;margin-left:.3rem}
p{margin:.45rem 0;color:#486076}
</style>
