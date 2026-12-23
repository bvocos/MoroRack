<script setup lang="ts">
import { computed, ref } from 'vue'
import { tramosDe, type Tramo } from './modulosRack'
import type { Estanteria } from './modelo'

const props = defineProps<{ pieza:Estanteria; indice:number; nivel:number }>()
const emit = defineEmits<{ cambiar:[lista:Tramo[] | null]; seleccionar:[indice:number] }>()
const lista = computed(()=>props.pieza.distribucion?.tramos ?? [])
const actual = computed(()=>lista.value[props.indice])
const destino = ref(0)
const asignado = computed(()=>tramosDe(props.pieza).reduce((s,t)=>s+t.largo,0))
const fmt = (n:number)=>n.toLocaleString('es-AR',{maximumFractionDigits:6})
function modificar(cambio:Tramo, indice=props.indice) {
  emit('cambiar',lista.value.map((t,i)=>i===indice ? cambio : t))
}
function editar(event:Event, clave:'cantidad'|'largoM'|'niveles'|'divisiones') {
  const input = event.target as HTMLInputElement
  const valor = input.value.trim()
  const n = Number(valor.replace(',','.'))
  if (valor && (!(n>0) || !Number.isFinite(n) || (clave!=='largoM' && (!Number.isInteger(n) || n>(clave==='niveles'?20:99)))) || (!valor && clave==='cantidad')) {
    input.setCustomValidity('Ingresá una medida positiva o una cantidad entera dentro del rango.')
    input.reportValidity()
    input.oninput=()=>input.setCustomValidity('')
    return
  }
  if (clave==='cantidad') return emit('cambiar',Array.from({length:n},(_,i)=>lista.value[i] ?? {}))
  const t = {...actual.value}
  if (clave==='divisiones') {
    t.divisiones = {...t.divisiones}
    if (valor) t.divisiones[props.nivel]=n
    else delete t.divisiones[props.nivel]
  } else t[clave]=valor?n:null
  modificar(t)
}
</script>
<template>
  <section class="tramos ancho">
    <button v-if="!actual" type="button" @click="emit('cambiar',[{}])">Personalizar por tramo</button>
    <template v-else>
      <h3>Tramos estructurales</h3>
      <small>Exterior {{ fmt(pieza.ancho) }} m · Asignado {{ fmt(asignado) }} m · Restante {{ fmt(pieza.ancho-asignado) }} m</small>
      <label>Tramos (1–99)<input id="cantidad-tramos" :value="lista.length" inputmode="numeric" @change="editar($event,'cantidad')"></label>
      <label>Tramo activo<select id="tramo-activo" :value="indice" @change="emit('seleccionar',Number(($event.target as HTMLSelectElement).value))">
        <option v-for="(_,i) in lista" :key="i" :value="i">Tramo {{ i+1 }}</option>
      </select></label>
      <label>Largo (m)<input id="largo-tramo" :value="actual.largoM ?? ''" placeholder="Automático" inputmode="decimal" @change="editar($event,'largoM')"></label>
      <label>Niveles (1–20)<input id="niveles-tramo" :value="actual.niveles ?? ''" :placeholder="String(pieza.niveles)" inputmode="numeric" @change="editar($event,'niveles')"></label>
      <label class="fila">Espacios del nivel {{ nivel }} (1–99)<input id="divisiones-tramo" :value="actual.divisiones?.[nivel] ?? ''" :placeholder="String(pieza.posicionesPorNivel)" inputmode="numeric" @change="editar($event,'divisiones')"></label>
      <small>Dejá el campo vacío para heredar. Elegí la bandeja o el espacio en la vista frontal.</small>
      <template v-if="lista.length>1">
        <select v-model="destino" aria-label="Tramo de destino"><option v-for="(_,i) in lista" :key="i" :value="i">A tramo {{ i+1 }}</option></select>
        <button type="button" :disabled="destino===indice || destino>=lista.length" @click="modificar({...actual},destino)">Copiar tramo</button>
        <button type="button" class="fila" @click="emit('cambiar',lista.map(()=>({...actual})))">Aplicar a todos los tramos</button>
      </template>
      <button type="button" @click="modificar({})">Restablecer tramo</button>
      <button type="button" @click="emit('cambiar',null)">Volver a uniforme</button>
    </template>
  </section>
</template>
<style scoped>
.tramos {display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:.6rem}
h3,small,.fila,button:only-child {grid-column:1/-1;margin:0}
input,select,button {width:100%;padding:.46rem;background:white;border:1px solid #bdcdd8;border-radius:6px;color:inherit;font:inherit}
button {cursor:pointer}
button:hover {background:#fff3dc}
button:disabled {opacity:.5}
</style>
