<script setup lang="ts">
import {ref, computed} from 'vue'
import {equipos, nuevoEquipo, errorMesa, type Accesorio} from './estaciones'
import type {Estanteria} from './modelo'
import type {Configuracion} from './mobiliario'
const props=defineProps<{pieza:Estanteria}>()
const emit=defineEmits<{cambiar:[config:Configuracion]}>()
const mesa=computed(()=>props.pieza.mueble?.tipo==='Mesa'?props.pieza.mueble:null)
const lista=computed(()=>mesa.value?.accesorios??[])
const indice=ref(-1)
const equipo=ref(nuevoEquipo('Monitor'))
const error=ref('')
const campos={ancho:'Ancho',profundidad:'Fondo',alto:'Alto',rotacion:'Giro (°)',x:'X · derecha',y:'Y · frente'}
function elegir(i:number) {
  indice.value=i
  equipo.value={...(lista.value[i]??nuevoEquipo('Monitor'))}
  error.value=''
}
function aplicar(quitar=false) {
  if(!mesa.value) return
  const accesorios=[...lista.value]
  if(quitar) accesorios.splice(indice.value,1)
  else accesorios[indice.value<0?accesorios.length:indice.value]={...equipo.value}
  const mueble={...mesa.value,accesorios}
  error.value=errorMesa({...props.pieza,mueble})??''
  if(error.value) return
  emit('cambiar',mueble)
  elegir(-1)
}
function tipo(t:Accesorio['tipo']) {
  const {apoyo,x,y,rotacion}=equipo.value
  equipo.value={...nuevoEquipo(t),apoyo,x,y,rotacion}
}
</script>
<template>
  <details class="ancho equipo" v-if="mesa">
    <summary>Accesorios · {{ lista.length }}</summary>
    <p>Medidas en metros desde el centro de la mesa. El estante superior ocupa la mitad trasera, a 60 cm del tablero.</p>
    <select aria-label="Accesorio" :value="indice" @change="elegir(Number(($event.target as HTMLSelectElement).value))">
      <option :value="-1">Nuevo accesorio</option>
      <option v-for="(a,i) in lista" :key="i" :value="i">{{i+1}} · {{a.tipo}} · {{a.apoyo}}</option>
    </select>
    <div class="datos">
      <label>Tipo<select id="eq-tipo" :value="equipo.tipo" @change="tipo(($event.target as HTMLSelectElement).value as Accesorio['tipo'])">
        <option v-for="(_,t) in equipos" :key="t" :value="t">{{t==='Lector'?'Lector de códigos':t}}</option>
      </select></label>
      <label>Apoyo<select id="eq-apoyo" v-model="equipo.apoyo" @change="equipo.y=equipo.apoyo==='Superior'?-pieza.profundidad/4:0">
        <option>Tablero</option><option v-if="mesa.estanteInferior">Inferior</option><option v-if="mesa.estanteSuperior">Superior</option>
      </select></label>
      <label v-for="(nombre,k) in campos" :key="k">{{nombre}}
        <input :id="'eq-'+k" type="number" step="any" v-model.number="equipo[k]">
      </label>
    </div>
    <p v-if="error" role="alert">{{error}}</p>
    <button type="button" @click="aplicar()">{{indice<0?'Agregar accesorio':'Aplicar accesorio'}}</button>
    <button type="button" v-if="indice>=0" @click="aplicar(true)">Quitar accesorio</button>
  </details>
</template>
<style scoped>
.equipo{font-size:.86rem}
summary{cursor:pointer;font-weight:600}
.datos{display:grid;grid-template-columns:1fr 1fr;gap:.5rem;margin:.5rem 0}
label{min-width:0}
input,select,button{width:100%;padding:.45rem;border:1px solid #cad5dc;border-radius:5px;background:white;color:inherit}
button{cursor:pointer;background:#edf3f7;margin-top:.25rem}
[role=alert]{color:#a43211}
</style>
