<script setup lang="ts">
import { computed, ref } from 'vue'
import Dialog from 'primevue/dialog'
import { capturar, type Plantilla } from './plantillas'
import { copia, nuevoId, codigoEstanteria, type Estanteria } from './modelo'
import type { Contenedor } from './contenedores'
import Button from 'primevue/button'
import Menu from 'primevue/menu'
import { catalogo, ficha, type TipoMueble } from './mobiliario'

const props=defineProps<{ pieza:Estanteria|null; contenedores:Contenedor[]; insertar:(t:Plantilla)=>boolean }>()
const emit = defineEmits<{ crear: [tipo: TipoMueble] }>()
const menu = ref<InstanceType<typeof Menu>>()
const opciones = computed(()=>[...Object.values(catalogo).map(f => ({
  label: f.nombre, command: () => emit('crear', f.opciones.tipo),
})),{separator:true},
  {label:'Mis plantillas',icon:'pi pi-folder-open',command:()=>abrir(false)},
  {label:'Guardar como plantilla',icon:'pi pi-bookmark',disabled:!props.pieza,command:()=>abrir(true)}
])
const clave='mororack.deposito.plantillas.v1'
const visible=ref(false)
const lista=ref<Plantilla[]>([])
const borrador=ref<Plantilla|null>(null)
const reemplazar=ref(false)
const error=ref('')
let lectura:string|null=null
function abrir(nueva:boolean) {
  error.value=''
  visible.value=true
  borrador.value=null
  lista.value=[]
  try {
    lectura=localStorage.getItem(clave)
    const datos=JSON.parse(lectura??'[]')
    if(!Array.isArray(datos)||datos.some(t=>!t?.pieza||!Array.isArray(t.contenedores))) throw new Error()
    lista.value=datos
  } catch { error.value='No se pudo leer el catálogo de este navegador.';return }
  if(nueva && props.pieza) {
    const nombre=ficha(props.pieza).nombre
    editar({id:nuevoId(),nombre,descripcion:'',categoria:nombre,...capturar(props.pieza,props.contenedores)})
  }
}
function editar(t:Plantilla,duplicar=false) {
  error.value=''
  reemplazar.value=false
  borrador.value=copia(t)
  if(duplicar) {
    borrador.value.id=nuevoId()
    borrador.value.nombre+=' (copia)'
  }
}
function persistir(datos:Plantilla[]) {
  try {
    if(localStorage.getItem(clave)!==lectura) {
      error.value='El catálogo cambió en otra pestaña. Volvé a abrirlo.'
      return
    }
    const texto=JSON.stringify(datos)
    localStorage.setItem(clave,texto)
    lectura=texto
    lista.value=datos
    borrador.value=null
    error.value=''
  } catch {error.value='No se pudo guardar en este navegador. Verificá el espacio disponible.'}
}
function guardar() {
  const t=borrador.value
  if(!t) return
  if(!t.nombre.trim()||!t.categoria.trim()) {error.value='Completá nombre y categoría.';return}
  const datos=reemplazar.value&&props.pieza?capturar(props.pieza,props.contenedores):{}
  const guardada={...t,...datos,nombre:t.nombre.trim(),categoria:t.categoria.trim()}
  persistir([...lista.value.filter(p=>p.id!==t.id),guardada])
}
function eliminar(t:Plantilla) {
  if(window.confirm('¿Eliminar la plantilla «'+t.nombre+'»? Los muebles del plano se conservan.'))
    persistir(lista.value.filter(p=>p.id!==t.id))
}
</script>

<template>
  <Button label="Mobiliario" icon="pi pi-plus" size="small" aria-haspopup="menu" @click="menu?.toggle($event)" />
  <Menu ref="menu" :model="opciones" popup />
  <Dialog v-model:visible="visible" modal :header="borrador?'Guardar plantilla':'Mis plantillas'" :style="{width:'34rem',maxWidth:'94vw'}">
    <div class="plantillas">
      <small>Catálogo de este navegador. Se copian la configuración y los contenedores vacíos.</small>
      <p v-if="error" role="alert">{{error}}</p>
      <form v-if="borrador" @submit.prevent="guardar">
        <label>Nombre<input v-model="borrador.nombre" required maxlength="100"></label>
        <label>Categoría<input v-model="borrador.categoria" required maxlength="80"></label>
        <label>Descripción<textarea v-model="borrador.descripcion" rows="2" maxlength="500"/></label>
        <label v-if="pieza && lista.some(t=>t.id===borrador?.id)">
          <input type="checkbox" v-model="reemplazar"> Actualizar configuración desde {{codigoEstanteria(pieza)}}
        </label>
        <div class="acciones">
          <Button type="submit" label="Guardar plantilla" size="small"/>
          <Button label="Cancelar" type="button" text size="small" @click="borrador=null;error=''"/>
        </div>
      </form>
      <template v-else>
        <Button v-if="pieza && !error" :label="'Guardar '+codigoEstanteria(pieza)+' como plantilla'" size="small" severity="secondary" @click="abrir(true)"/>
        <p v-if="!lista.length && !error">Seleccioná un mueble configurado y elegí Guardar como plantilla.</p>
        <article v-for="t in lista" :key="t.id">
          <strong>{{t.nombre}}</strong> · {{t.categoria}}
          <small>{{ficha(t.pieza).nombre}} · {{t.pieza.ancho}} × {{t.pieza.profundidad}} × {{t.pieza.alto}} m · {{t.contenedores.length}} contenedores</small>
          <p v-if="t.descripcion">{{t.descripcion}}</p>
          <div class="acciones">
            <Button label="Insertar" icon="pi pi-plus" size="small" @click="insertar(t) && (visible=false)"/>
            <Button label="Editar" size="small" text @click="editar(t)"/>
            <Button label="Duplicar" size="small" text @click="editar(t,true)"/>
            <Button label="Eliminar" size="small" text severity="danger" @click="eliminar(t)"/>
          </div>
        </article>
      </template>
    </div>
  </Dialog>
</template>

<style scoped>
.plantillas,form{display:grid;gap:.75rem;overflow-wrap:anywhere}
article{border-top:1px solid var(--linea);padding-top:.65rem}
small{display:block;color:var(--suave)}
.acciones{display:flex;gap:.3rem;flex-wrap:wrap;margin-top:.45rem}
input:not([type=checkbox]),textarea{display:block;width:100%;border:1px solid var(--linea);padding:.5rem;font:inherit;border-radius:6px}
[role=alert]{color:#a43211}
</style>
