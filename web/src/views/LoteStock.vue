<script setup lang="ts">
import { ref, watch, onMounted } from 'vue'
import Button from 'primevue/button'
import { http, mensajeError } from '@/shared/api/httpClient'
import { nombreCompleto, verCantidad, type ArticuloStock } from '@/stock'

interface Lote {
  sectores:{id:string;nombre:string}[]
  marcas:string[]
  categorias:string[]
  filas:{articulo:ArticuloStock;ubicado:number}[]
  mas:boolean
}
const props=defineProps<{articulo?:ArticuloStock;bloqueado:boolean;configurar:boolean}>()
const sector=defineModel<string>('sector',{required:true})
const emitir=defineEmits<{elegir:[articulo:ArticuloStock];clasificado:[id:string]}>()
const datos=ref<Lote>()
const producto=ref('')
const marca=ref('')
const categoria=ref('')
const pagina=ref(0)
const error=ref('')
const guardando=ref(false)
const fichaMarca=ref('')
const fichaCategoria=ref('')
watch(()=>props.articulo,a=>{
  fichaMarca.value=a?.marcaLocal??''
  fichaCategoria.value=a?.categoriaLocal??''
},{immediate:true})

let solicitud=0
async function actualizar(p=pagina.value) {
  const turno=++solicitud
  error.value=''
  try {
    const {data}=await http.get<Lote>('/stock/progreso',{params:{producto:producto.value,marca:marca.value,categoria:categoria.value,pagina:p}})
    if(turno!==solicitud) return
    datos.value=data
    pagina.value=p
  } catch(e) { if(turno===solicitud) error.value=mensajeError(e) }
}
async function guardar() {
  if(!props.articulo || guardando.value) return
  const id=props.articulo.id
  guardando.value=true
  try {
    await http.put('/stock/articulos/'+id+'/clasificacion',{marca:fichaMarca.value,categoria:fichaCategoria.value})
    emitir('clasificado',id)
  } catch(e) {error.value=mensajeError(e)}
  finally {guardando.value=false}
}
onMounted(()=>actualizar())
defineExpose({actualizar})
</script>

<template>
  <div class="lote">
    <label>Sector de destino
      <select v-model="sector" :disabled="bloqueado">
        <option value="">Cualquier sector</option>
        <option v-for="s in datos?.sectores" :key="s.id" :value="s.id">{{s.nombre}}</option>
      </select>
    </label>
    <details>
      <summary>Buscar por producto, marca o categoría</summary>
      <form @submit.prevent="actualizar(0)">
        <input v-model="producto" aria-label="Producto" placeholder="Código, barras o nombre">
        <select v-model="marca" aria-label="Marca" @change="actualizar(0)">
          <option value="">Todas las marcas</option>
          <option v-for="m in datos?.marcas" :key="m">{{m}}</option>
        </select>
        <select v-model="categoria" aria-label="Categoría" @change="actualizar(0)">
          <option value="">Todas las categorías</option>
          <option v-for="c in datos?.categorias" :key="c">{{c}}</option>
        </select>
        <Button size="small" type="submit" label="Buscar"/>
      </form>
      <div class="resultados">
        <button v-for="f in datos?.filas" :key="f.articulo.id" type="button" :disabled="bloqueado" @click="emitir('elegir',f.articulo); ($event.currentTarget as HTMLElement).closest('details')?.removeAttribute('open')">
          {{f.articulo.codigo}} · {{nombreCompleto(f.articulo)}}<br>
          <small>Ubicado {{verCantidad(f.ubicado)}} · Dux {{f.articulo.stockDux===null?'sin dato':verCantidad(f.articulo.stockDux)}}</small>
        </button>
      </div>
      <p v-if="datos && !datos.filas.length">Sin resultados.</p>
      <Button v-if="pagina" text size="small" label="Anterior" @click="actualizar(pagina-1)"/>
      <Button v-if="datos?.mas" text size="small" label="Siguiente" @click="actualizar(pagina+1)"/>
    </details>
    <details v-if="articulo && configurar">
      <summary>Clasificar {{articulo.codigo}} en MoroRack</summary>
      <form @submit.prevent="guardar">
        <input v-model="fichaMarca" aria-label="Marca local" placeholder="Marca local" maxlength="100">
        <input v-model="fichaCategoria" aria-label="Categoría local" placeholder="Categoría local" maxlength="100">
        <Button type="submit" size="small" :disabled="bloqueado" :loading="guardando" label="Guardar clasificación"/>
      </form>
    </details>
    <p v-if="error" role="alert">{{error}}</p>
  </div>
</template>

<style scoped>
.lote { display:grid; gap:.5rem; margin:.6rem 0; min-width:0; }
summary { cursor:pointer; padding:.35rem 0; }
form { display:flex; flex-wrap:wrap; gap:.4rem; }
input,select,.resultados button { background:white; font:inherit; color:inherit; padding:.65rem; border:1px solid #cbd5e1; border-radius:6px; max-width:100%; }
.resultados { display:grid; max-height:32vh; overflow:auto; margin-top:.5rem; }
.resultados button { text-align:left; cursor:pointer; overflow-wrap:anywhere; }
</style>
