<script setup lang="ts">
import {computed,nextTick,onMounted,ref,watch} from 'vue'
import Button from 'primevue/button'
import {http,mensajeError} from '@/shared/api/httpClient'
import {leerCantidad,verCantidad} from '@/stock'
import {usarTrabajoPendiente} from '@/version'

interface Jornada {
  id:string; nombre:string; fecha:string; dias:number; operario:string; estado:string
}
interface Linea {
  id:string; prioridad?:string|null; lugar:string; producto:string; articuloId:string|null; cantidad:number|null; saldo:number|null
  completa:boolean; recontar:boolean; usuario:string|null; contadaEn:string|null
}
interface Detalle extends Jornada {
  mia:boolean; version:number; lineas:Linea[]
  codigos:{id:string;codigo:string;codigosBarra:string[]}[]
  historial:{accion:string; usuario:string; fechaHora:string; detalle:string|null}[]
}
interface Opcion {id:string;nombre:string}
interface Lista {
  hoy:string; jornadas:(Jornada & {hechas:number;total:number})[]
  opciones:{operarios:Record<string,string>; sectores:Opcion[]; muebles:Opcion[]; marcas:string[]; categorias:string[]}|null
}
const url='/stock/ciclicos'
const lista=ref<Lista>(),j=ref<Detalle>()
const gestion=computed(()=>lista.value?.opciones)
const criterio=ref('Sector'),valor=ref(''),fecha=ref(''),dias=ref(0),operario=ref('')
const error=ref(''),ocupado=ref(false),nota=ref(''),elegida=ref(''),cantidad=ref('')
const lector=ref<HTMLInputElement>(),codigo=ref(''),ultimo=ref(''),encontrado=ref('')
const fisicos=computed(()=>criterio.value==='Sector'?gestion.value?.sectores:criterio.value==='Mobiliario'?gestion.value?.muebles:null)
const grupos=computed(()=>criterio.value==='Marca'?gestion.value?.marcas:criterio.value==='Categoría'?gestion.value?.categorias:null)
const pendientes=computed(()=>j.value?.lineas.filter(x=>!x.completa)??[])
const linea=computed(()=>pendientes.value.find(x=>x.id===elegida.value))
const contar=computed(()=>j.value?.mia && j.value.estado==='En curso')
const n=computed(()=>/^0+([.,]0{1,3})?$/.test(cantidad.value.trim())?0:leerCantidad(cantidad.value))
const diferencias=computed(()=>j.value?.lineas.filter(x=>x.saldo!==null && x.saldo!==x.cantidad)??[])
watch(criterio,()=>valor.value='')
// Un conteo a medio cargar no se pierde por recargar sola ante una versión nueva.
usarTrabajoPendiente(()=>ocupado.value || contar.value && linea.value && cantidad.value.trim()!==(linea.value.cantidad==null?'':String(linea.value.cantidad))?'el conteo cíclico a medio cargar':null)
function seleccionar(l?:Linea){
  elegida.value=l?.id??''
  cantidad.value=l?.cantidad==null?'':String(l.cantidad)
  ultimo.value=codigo.value=encontrado.value=''
  error.value=''
}
async function cargar(id?:string,preferida?:string){
  if(id){
    j.value=(await http.get<Detalle>(url+'/'+id)).data
    seleccionar(pendientes.value.find(x=>x.id===preferida)??pendientes.value[0])
  }else{
    lista.value=(await http.get<Lista>(url)).data
    fecha.value=lista.value.hoy
    j.value=undefined
  }
  operario.value=nota.value=''
}
async function ejecutar(tarea:()=>Promise<void>){
  if(ocupado.value) return
  ocupado.value=true
  error.value=''
  try {await tarea()}
  catch(e){
    if(j.value) {
      try {await cargar(j.value.id,elegida.value)} catch { /* mantener el error de la operación */ }
    }
    error.value=mensajeError(e)
  }finally{
    ocupado.value=false
    await nextTick()
    if(contar.value) lector.value?.focus()
  }
}
onMounted(()=>ejecutar(()=>cargar()))
function crear(){
  void ejecutar(async()=>{
    const {data}=await http.post(url,{criterio:criterio.value,valor:valor.value,fecha:fecha.value,dias:dias.value,operarioId:operario.value})
    await cargar(data.id)
  })
}
function paso(accion:string,l?:Linea){
  const actual=j.value
  if(!actual) return
  void ejecutar(async()=>{
    const mide=accion==='parcial'||accion==='contar'
    await http.post(url+'/'+actual.id,{
      accion,version:actual.version,lineaId:l?.id,nota:nota.value,operarioId:operario.value||null,
      cantidad:mide?n.value:null,codigo:accion==='agregar'?encontrado.value:mide?ultimo.value:null
    })
    await cargar(actual.id,accion==='parcial'?l?.id:undefined)
  })
}
function leer(){
  const texto=codigo.value.trim()
  if(!texto || !j.value) return
  codigo.value=''
  error.value=''
  const lugar=pendientes.value.find(x=>x.lugar===texto)
  if(lugar){
    if(cantidad.value!=='' && n.value!==linea.value?.cantidad){error.value='Guardá el parcial antes de cambiar de ubicación.';return}
    seleccionar(lugar)
    return
  }
  const variantes=j.value.codigos.filter(a=>a.codigosBarra.includes(texto))
  const ids=(variantes.length?variantes:j.value.codigos.filter(a=>a.codigo===texto)).map(a=>a.id)
  if(!linea.value?.articuloId || !ids.includes(linea.value.articuloId) || ids.length!==1){
    error.value='Código incorrecto o compartido. Verificá ubicación y variante antes de continuar.'
    return
  }
  if(cantidad.value && n.value===null){error.value='Revisá la cantidad.';return}
  cantidad.value=String(((n.value??0)*1000+1000)/1000)
  ultimo.value=texto
  lector.value?.focus()
}
function detalleEvento(texto:string){
  const datos=JSON.parse(texto)
  return [datos.Lugar,datos.Producto,datos.Cantidad,datos.Nota,datos.Codigo,datos.OperarioId].filter(x=>x!=null && x!=='').join(' · ')
}
</script>

<template>
  <section class="ciclo">
    <Button v-if="j" label="Ver jornadas" text :disabled="ocupado" @click="ejecutar(()=>cargar())"/>
    <p v-if="error" role="alert">{{error}}</p>
    <template v-if="!j">
      <details v-if="gestion">
        <summary>Programar jornada</summary>
        <form @submit.prevent="crear">
          <select v-model="criterio" aria-label="Alcance">
            <option v-for="k in ['Sector','Mobiliario','Ubicación','Marca','Categoría','SKU']" :key="k" :value="k">{{k==='SKU'?'Modelo':k}}</option>
          </select>
          <select v-if="fisicos" v-model="valor" required aria-label="Selección">
            <option value="">Elegí {{criterio}}</option>
            <option v-for="o in fisicos" :key="o.id" :value="o.id">{{o.nombre}}</option>
          </select>
          <select v-else-if="grupos" v-model="valor" required aria-label="Selección">
            <option value="">Elegí {{criterio}}</option>
            <option v-for="g in grupos" :key="g">{{g}}</option>
          </select>
          <input v-else v-model.trim="valor" :placeholder="criterio==='SKU'?'Modelo':'Código de '+criterio" required/>
          <select v-model="operario" required aria-label="Operario de conteo">
            <option value="">Asignar a…</option>
            <option v-for="(nombre,id) in gestion.operarios" :key="id" :value="id">{{nombre}}</option>
          </select>
          <label>Inicio<input v-model="fecha" type="date" required/></label>
          <label>Repetir cada cuántos días (0 para una vez)<input v-model.number="dias" type="number" min="0" max="3650" required/></label>
          <Button type="submit" label="Programar" :loading="ocupado"/>
        </form>
      </details>
      <p v-if="lista && !lista.jornadas.length">Sin jornadas asignadas.</p>
      <button v-for="f in lista?.jornadas" :key="f.id" class="tarjeta" :disabled="ocupado" @click="ejecutar(()=>cargar(f.id))">
        <b>{{f.nombre}} · {{f.estado}}</b>
        <small>{{f.fecha}} · {{f.operario}} · {{f.hechas}}/{{f.total}} líneas</small>
      </button>
    </template>
    <template v-else>
      <b>{{j.nombre}} · {{j.estado}}</b>
      <small>{{j.operario}} · {{j.fecha}} · {{j.dias?'Cada '+j.dias+' días':'Una vez'}}</small>
      <template v-if="j.lineas.length">
        <progress :max="j.lineas.length" :value="j.lineas.length-pendientes.length"/>
        <span>{{j.lineas.length-pendientes.length}} de {{j.lineas.length}} líneas · {{new Set(pendientes.map(x=>x.lugar)).size}} ubicaciones pendientes</span>
      </template>
      <fieldset :disabled="ocupado">
        <Button v-if="j.mia && j.estado==='Programada'" label="Iniciar conteo" :disabled="j.fecha>(lista?.hoy??'')" @click="paso('iniciar')"/>
        <Button v-if="j.mia && j.estado==='Pausada'" label="Reanudar" @click="paso('reanudar')"/>
        <template v-if="contar">
          <template v-if="linea">
            <strong><span v-if="linea.prioridad">ABC {{linea.prioridad}} · </span>{{linea.lugar}} · {{linea.producto}}</strong>
            <b v-if="linea.recontar">Reconteo pendiente</b>
            <form @submit.prevent="leer">
              <input ref="lector" v-model="codigo" autocomplete="off" placeholder="Escaneá ubicación o producto" aria-label="Lectura cíclica"/>
              <Button type="submit" label="Leer" text/>
            </form>
            <label>Total contado hasta ahora<input v-model="cantidad" inputmode="decimal" placeholder="Cantidad física"/></label>
            <small>Cada lectura de producto suma uno. El total manual reemplaza el parcial.</small>
            <div class="fila">
              <Button label="Guardar parcial" severity="secondary" :disabled="n===null || !!codigo" @click="paso('parcial',linea)"/>
              <Button label="Confirmar conteo" :disabled="n===null || !!codigo" @click="paso('contar',linea)"/>
            </div>
            <details>
              <summary>Producto encontrado en {{linea.lugar}}</summary>
              <input v-model.trim="encontrado" placeholder="Código único de variante"/>
              <Button label="Agregar al conteo" :disabled="!encontrado" @click="paso('agregar',linea)"/>
            </details>
          </template>
          <Button v-else label="Enviar a revisión" @click="paso('enviar')"/>
          <Button label="Pausar" text :disabled="!!cantidad && n!==linea?.cantidad" @click="paso('pausar')"/>
        </template>
        <details v-if="pendientes.length">
          <summary>Ubicaciones pendientes</summary>
          <button v-for="l in pendientes" :key="l.id" class="tarjeta" :disabled="!contar || (!!cantidad && n!==linea?.cantidad)" @click="seleccionar(l)">
            {{l.prioridad?'ABC '+l.prioridad+' · ':''}}{{l.lugar}} · {{l.producto}} {{l.recontar?' · Recontar':''}}
          </button>
        </details>
        <template v-if="gestion && ['En revisión','Aprobada'].includes(j.estado)">
          <strong>{{diferencias.length}} diferencias</strong>
          <article v-for="l in diferencias" :key="l.id">
            {{l.lugar}} · {{l.producto}} · Saldo {{l.saldo}} · Contado {{l.cantidad}} · Diferencia {{verCantidad((l.cantidad??0)-(l.saldo??0))}}
            <Button v-if="j.estado==='En revisión'" label="Pedir reconteo" text @click="paso('recontar',l)"/>
          </article>
          <details>
            <summary>Resultados por ubicación</summary>
            <p v-for="l in j.lineas" :key="l.id">{{l.lugar}} · {{l.producto}} · {{l.cantidad}} · {{l.usuario}} {{l.contadaEn?new Date(l.contadaEn).toLocaleString():''}}</p>
          </details>
          <template v-if="j.estado==='En revisión'">
            <input v-model.trim="nota" maxlength="300" placeholder="Motivo de las diferencias"/>
            <Button label="Aprobar sin ajustar stock" :disabled="!!diferencias.length && !nota" @click="paso('aprobar')"/>
          </template>
        </template>
        <details v-if="gestion && !['Aprobada','Cancelada'].includes(j.estado)">
          <summary>Administrar jornada</summary>
          <select v-model="operario" aria-label="Nuevo operario">
            <option value="">Otro operario</option>
            <option v-for="(nombre,id) in gestion.operarios" :key="id" :value="id">{{nombre}}</option>
          </select>
          <Button label="Reasignar" :disabled="!operario" @click="paso('asignar')"/>
          <Button label="Cancelar jornada" text severity="danger" @click="paso('cancelar')"/>
        </details>
      </fieldset>
      <details>
        <summary>Historial</summary>
        <p v-for="(h,i) in j.historial" :key="i">{{new Date(h.fechaHora).toLocaleString()}} · {{h.usuario}} · {{h.accion}} {{h.detalle?detalleEvento(h.detalle):''}}</p>
      </details>
    </template>
  </section>
</template>

<style scoped>
.ciclo,fieldset,form,.tarjeta {display:grid;gap:.65rem;grid-template-columns:minmax(0,1fr);min-width:0;border:0;padding:0;overflow-wrap:anywhere}
input,select,.tarjeta {width:100%;min-width:0;font-size:1rem;padding:.75rem;border:1px solid #cbd5e1;border-radius:.4rem;background:white;color:inherit;text-align:left}
summary,.tarjeta {cursor:pointer}
summary {padding:.7rem 0}
progress {width:100%;accent-color:#b45309}
.fila {display:flex;gap:.5rem;flex-wrap:wrap}
[role=alert] {color:#992e13}
</style>
