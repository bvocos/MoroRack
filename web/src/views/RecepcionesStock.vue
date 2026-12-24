<script setup lang="ts">
import {computed,nextTick,onMounted,ref,watch} from 'vue'
import Button from 'primevue/button'
import {http,mensajeError} from '@/shared/api/httpClient'
import {leerCantidad,nombreCompleto,nuevoIdLectura,verCantidad,type ArticuloStock,type Lectura} from '@/stock'
import SelectorUbicacion from './SelectorUbicacion.vue'

defineEmits<{volver:[]}>()
interface Lugar {id:string;codigo:string}
interface Fila {id:string;origen:string;referencia:string;estado:string;responsable:string;actualizada:string}
interface Linea {articulo:ArticuloStock;esperada:number;recibida:number;controlada:number;danada:number;almacenada:number}
interface Detalle extends Fila {
  version:number;zona:string;lineas:Linea[]
  historial:{usuario:string;fechaHora:string;descripcion:string}[]
}
const url='/stock/recepciones'
const datos=ref<{lista:Fila[];zonas:Lugar[];cuarentena:Lugar[]}>()
const r=ref<Detalle>()
const origen=ref('Manual'),referencia=ref(''),zona=ref(''),cuarentena=ref('')
const ocupado=ref(false),error=ref(''),aviso=ref('')
const accion=ref('esperar'),cantidad=ref('1'),nota=ref(''),exceso=ref(false)
const codigo=ref(''),lector=ref<HTMLInputElement>(),destino=ref<Lugar>()
const variantes=ref<ArticuloStock[]>([]),id=ref('')
const producto=computed(()=>variantes.value.find(a=>a.id===id.value))
const linea=computed(()=>r.value?.lineas.find(l=>l.articulo.id===id.value))
const n=computed(()=>leerCantidad(cantidad.value))
const excede=computed(()=>accion.value==='recibir' && (linea.value?.recibida??0)+(n.value??0)>(linea.value?.esperada??0))
const acciones={esperar:'Cargar cantidad esperada',recibir:'Recibir',controlar:'Controlar en buen estado',daño:'Enviar a cuarentena',guardar:'Almacenar'}
function limpiar(){
  id.value=codigo.value=nota.value=''
  cantidad.value='1'
  variantes.value=[]
  exceso.value=false
  destino.value=undefined
}
watch(accion,limpiar)
watch([id,cantidad],()=>{exceso.value=false;destino.value=undefined})
async function ejecutar(tarea:()=>Promise<void>){
  if(ocupado.value) return
  ocupado.value=true
  error.value=aviso.value=''
  try {await tarea()} catch(e){error.value=mensajeError(e)}
  finally {
    ocupado.value=false
    await nextTick()
    if(!error.value && !producto.value) lector.value?.focus()
  }
}
async function listar(){
  datos.value=(await http.get(url)).data
  zona.value=datos.value?.zonas[0]?.id??''
  cuarentena.value=datos.value?.cuarentena[0]?.id??''
  r.value=undefined
  limpiar()
}
onMounted(()=>ejecutar(listar))
function abrir(f?:Fila){
  void ejecutar(async()=>{
    const {data}=f?await http.get<Detalle>(url+'/'+f.id):await http.post<Detalle>(url,{
      origen:origen.value,referencia:referencia.value,ubicacionId:zona.value
    })
    r.value=data
    limpiar()
    referencia.value=''
    accion.value=data.lineas.length?'recibir':'esperar'
  })
}
function leer(){
  const texto=codigo.value.trim()
  if(!texto) return
  void ejecutar(async()=>{
    const {data}=await http.get<Lectura>('/stock/lectura',{params:{codigo:texto}})
    if(data.tipo==='ubicacion' && accion.value==='guardar' && producto.value){
      destino.value=data.ubicacion
      codigo.value=''
      return
    }
    if(data.tipo!=='articulo') throw new Error('Escaneá un producto válido.')
    destino.value=undefined
    exceso.value=false
    variantes.value=data.articulos
    id.value=data.articulos.length===1?data.articulos[0]!.id:''
    lectura.value=texto
    codigo.value=''
  })
}
const lectura=ref('')
function registrar(tipo:string){
  const actual=r.value
  if(!actual) return
  void ejecutar(async()=>{
    const paso=tipo in acciones
    const cuerpo={accion:tipo,version:actual.version,idLectura:nuevoIdLectura(),nota:nota.value,
      ...(paso?{articuloId:id.value,codigo:lectura.value,cantidad:n.value,aceptarExceso:exceso.value,
        destinoId:tipo==='daño'?cuarentena.value:destino.value?.id}:{})}
    r.value=(await http.post<Detalle>(url+'/'+actual.id,cuerpo)).data
    aviso.value='Registrado · '+r.value.historial[0]?.descripcion
    limpiar()
  })
}
</script>

<template>
  <section class="recepcion">
    <div class="fila">
      <Button label="Stock" icon="pi pi-arrow-left" text :disabled="ocupado" @click="$emit('volver')"/>
      <Button v-if="r" label="Todas las recepciones" text :disabled="ocupado" @click="ejecutar(listar)"/>
    </div>
    <h1>Recepciones</h1>
    <p v-if="error" role="alert">{{error}} <Button label="Actualizar" text :disabled="ocupado" @click="r?abrir(r):ejecutar(listar)"/></p>
    <p v-if="aviso" role="status">{{aviso}}</p>
    <fieldset v-if="datos && !r" :disabled="ocupado">
      <legend>Nueva recepción</legend>
      <select v-model="origen" aria-label="Origen"><option>Manual</option><option>Dux</option></select>
      <label>{{origen==='Dux'?'Identificador del comprobante de Dux':'Referencia manual'}}
        <input v-model.trim="referencia" maxlength="100"/>
      </label>
      <small v-if="origen==='Dux'">Vínculo por referencia. Cargá las líneas del comprobante manualmente.</small>
      <label>Zona de recepción
        <select v-model="zona"><option v-for="z in datos.zonas" :key="z.id" :value="z.id">{{z.codigo}}</option></select>
      </label>
      <small v-if="!datos.zonas.length">Primero configurá una zona de recepción en Depósito.</small>
      <Button label="Crear recepción" :disabled="!zona || !referencia || ocupado" @click="abrir()"/>
    </fieldset>
    <template v-if="!r">
      <button v-for="f in datos?.lista" :key="f.id" class="registro" :disabled="ocupado" @click="abrir(f)">
        <b>{{f.origen}} · {{f.referencia}} · {{f.estado}}</b>
        <small>{{f.responsable}} · {{new Date(f.actualizada).toLocaleString()}}</small>
      </button>
    </template>
    <template v-else>
      <strong>{{r.origen}} · {{r.referencia}} · {{r.zona}} · {{r.estado}}</strong>
      <Button v-if="r.estado==='Pausada'" label="Continuar" :disabled="ocupado" @click="registrar('continuar')"/>
      <fieldset v-if="r.estado==='Abierta'" :disabled="ocupado">
        <select v-model="accion" aria-label="Operación">
          <option v-for="(texto,k) in acciones" :key="k" :value="k">{{texto}}</option>
        </select>
        <div class="fila">
          <input ref="lector" v-model="codigo" autocomplete="off" aria-label="Código" :placeholder="accion==='guardar' && producto?'Escaneá el destino':'Escaneá producto o SKU'" @keydown.enter.prevent="leer"/>
          <Button label="Leer" :disabled="!codigo.trim()" @click="leer"/>
        </div>
        <select v-if="variantes.length>1" v-model="id" aria-label="Variante">
          <option value="">Elegí la variante</option>
          <option v-for="a in variantes" :key="a.id" :value="a.id">{{nombreCompleto(a)}}</option>
        </select>
        <template v-if="producto">
          <b>{{nombreCompleto(producto)}} · {{producto.nombre}}</b>
          <label>Cantidad<input v-model="cantidad" inputmode="decimal" @focus="($event.target as HTMLInputElement).select()"/></label>
          <label v-if="excede"><input v-model="exceso" type="checkbox"/> Confirmar excedente o producto no previsto</label>
          <template v-if="accion==='daño'">
            <select v-model="cuarentena" aria-label="Cuarentena">
              <option v-for="z in datos?.cuarentena" :key="z.id" :value="z.id">{{z.codigo}}</option>
            </select>
            <small v-if="!cuarentena">Falta una zona de cuarentena activa.</small>
          </template>
          <template v-if="accion==='guardar'">
            <strong>Destino · {{destino?.codigo??'Elegí o escaneá una ubicación'}}</strong>
            <SelectorUbicacion titulo="Almacenar" :producto="id" :cantidad="n??0" sector="" :elegida-id="destino?.id??null"
              :bloqueado="ocupado?'Guardando…':null" @elegir="destino=$event"/>
          </template>
        </template>
        <input v-model.trim="nota" placeholder="Nota o incidencia" aria-label="Nota" maxlength="200"/>
        <Button v-if="producto" :label="acciones[accion as keyof typeof acciones]" :loading="ocupado"
          :disabled="!n || !!codigo || (excede && (!exceso || !nota)) || (accion==='guardar' && !destino) || (accion==='daño' && (!cuarentena || !nota))"
          @click="registrar(accion)"/>
        <div class="fila">
          <Button label="Registrar incidencia" severity="secondary" :disabled="!nota" @click="registrar('incidencia')"/>
          <Button label="Pausar" text @click="registrar('pausar')"/>
        </div>
      </fieldset>
      <article v-for="l in r.lineas" :key="l.articulo.id">
        <b>{{nombreCompleto(l.articulo)}} · {{l.articulo.nombre}}</b>
        <div>Esperadas {{verCantidad(l.esperada)}} · Recibidas {{verCantidad(l.recibida)}}</div>
        <div>Controladas {{verCantidad(l.controlada)}} · Dañadas {{verCantidad(l.danada)}} · Almacenadas {{verCantidad(l.almacenada)}}</div>
        <strong v-if="l.esperada!==l.recibida">{{l.esperada>l.recibida?'Faltan':'Exceden'}} {{verCantidad(Math.abs(l.esperada-l.recibida))}}</strong>
      </article>
      <details v-if="r.estado==='Abierta'">
        <summary>Finalizar recepción</summary>
        <p>El cierre es definitivo. Si hay diferencias o daños, explicalos en la nota.</p>
        <Button label="Confirmar cierre" :disabled="ocupado || !!producto" @click="registrar('cerrar')"/>
      </details>
      <details><summary>Historial e incidencias</summary>
        <p v-for="(h,i) in r.historial" :key="i">{{new Date(h.fechaHora).toLocaleString()}} · {{h.usuario}} · {{h.descripcion}}</p>
      </details>
    </template>
  </section>
</template>

<style scoped>
.recepcion,fieldset,.registro,article {display:grid;grid-template-columns:minmax(0,1fr);gap:.6rem;min-width:0;overflow-wrap:anywhere}
.recepcion {max-width:54rem;margin:auto}
fieldset,.registro,article {padding:.75rem;background:white;border:1px solid #cbd5e1;border-radius:.5rem;color:inherit;text-align:left}
.fila {display:flex;gap:.5rem;flex-wrap:wrap}
input:not([type=checkbox]),select {min-width:0;width:100%;font-size:1rem;padding:.7rem;border:1px solid #cbd5e1;border-radius:.4rem}
.fila>input {flex:1 1 10rem}
summary,.registro {cursor:pointer;padding:.8rem}
[role=alert] {color:#982914}
</style>
