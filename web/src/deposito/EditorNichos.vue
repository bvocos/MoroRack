<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { codigoUbicacion, type Estanteria } from './modelo'
import { claveNicho, ejeComun, errorNichos, moverDivisor, transformar, type Nicho } from './nichos'

const props=defineProps<{pieza:Estanteria; clave:number; editable:boolean}>()
const emit=defineEmits<{ elegir:[clave:number]; cambiar:[nichos:Nicho[]|null,ultimo:number] }>()
const lista=computed(()=>props.pieza.distribucion!.nichos!)
const ultimo=computed(()=>props.pieza.distribucion?.ultimoNicho ?? 0)
const actual=computed(()=>lista.value.find(n=>claveNicho(n)===props.clave) ?? lista.value[0]!)
const vecinos=computed(()=>lista.value.filter(n=>n!==actual.value && ejeComun(actual.value,n)))
const otra=ref(0)
const vecino=computed(()=>vecinos.value.find(n=>claveNicho(n)===otra.value) ?? vecinos.value[0])
const error=ref('')
const svg=ref<SVGSVGElement>()
const previa=ref<Nicho[]|null>(null)
const codigo=(n:Nicho)=>codigoUbicacion(props.pieza,n.nivel,n.posicion)
const ancho=computed(()=>props.pieza.ancho*100)
const alto=computed(()=>props.pieza.alto*100)
const eje=computed(()=>vecino.value && ejeComun(actual.value,vecino.value))
const visibles=computed(()=>previa.value ?? lista.value)
function vista(n:Nicho) {
  return visibles.value.find(p=>claveNicho(p)===claveNicho(n)) ?? n
}
const limite=computed(()=>eje.value && vecino.value ? Math.max(vista(actual.value)[eje.value],vista(vecino.value)[eje.value]) : 0)
function editarDivisor(input:HTMLInputElement) {
  if (!vecino.value) return
  const valor=Number(input.value.replace(',','.'))
  const par=moverDivisor(actual.value,vecino.value,valor)
  if(!aplicar(reemplazar(par))) input.value=texto(limite.value)
}
const campos={ancho:'Ancho útil',alto:'Altura útil',x:'Desde la izquierda',z:'Desde la base'}
const texto=(n:number)=>String(+n.toPrecision(14)).replace('.',',')
watch(actual,()=>{ error.value=''; previa.value=null })
function reemplazar(nuevos:Nicho[]) {
  return lista.value.map(n=>nuevos.find(p=>claveNicho(n)===claveNicho(p)) ?? n)
}
function aplicar(nichos:Nicho[],contador=ultimo.value) {
  error.value=errorNichos(props.pieza,nichos) ?? ''
  if(error.value) return false
  emit('cambiar',nichos,contador)
  return true
}
function editar(k:keyof typeof campos,input:HTMLInputElement) {
  const valor=input.value.trim()?Number(input.value.replace(',','.')):NaN
  if(!aplicar(reemplazar([{...actual.value,[k]:valor}]))) input.value=texto(actual.value[k])
}
function cambiarForma(tipo:'x'|'z'|Nicho) {
  const cambio=transformar(lista.value,actual.value,tipo,ultimo.value)
  if(!cambio) { error.value='No hay una unión válida o se agotaron los códigos de nicho.'; return }
  if(aplicar(cambio.nichos,cambio.ultimoNicho)) emit('elegir',cambio.seleccion)
}
function arrastrar(e:PointerEvent) {
  if(!previa.value || !vecino.value || !eje.value) return
  const p=new DOMPoint(e.clientX,e.clientY).matrixTransform(svg.value!.getScreenCTM()!.inverse())
  const valor=eje.value==='x'?p.x:alto.value-p.y
  const nuevos=reemplazar(moverDivisor(actual.value,vecino.value,valor))
  error.value=errorNichos(props.pieza,nuevos) ?? ''
  if(!error.value) previa.value=nuevos
}
function soltar(){
  if(previa.value && !error.value && previa.value!==lista.value) aplicar(previa.value)
  previa.value=null
}
</script>
<template>
  <h3>Nichos personalizados</h3>
  <svg ref="svg" :viewBox="[0,0,ancho,alto].join(' ')" aria-label="Vista frontal del mueble" @pointermove="arrastrar" @pointerup="soltar" @pointercancel="previa=null">
    <rect :width="ancho" :height="alto" fill="#f1f1ec" stroke="#566963" vector-effect="non-scaling-stroke"/>
    <rect v-for="n in previa ?? lista" :key="claveNicho(n)" :x="n.x" :y="alto-n.z-n.alto" :width="n.ancho" :height="n.alto"
      :fill="claveNicho(n)===claveNicho(actual)?'#b05a17':vecino && claveNicho(n)===claveNicho(vecino)?'#a2c6cb':'#dad8cf'"
      stroke="white" vector-effect="non-scaling-stroke" @click="emit('elegir',claveNicho(n))">
      <title>{{ codigo(n) }} · {{ texto(n.ancho) }} × {{ texto(n.alto) }} cm</title>
    </rect>
    <line v-if="eje && editable" :x1="eje==='x'?limite:actual.x" :x2="eje==='x'?limite:actual.x+actual.ancho"
      :y1="alto-(eje==='z'?limite:actual.z)" :y2="alto-(eje==='z'?limite:actual.z+actual.alto)"
      stroke="#156981" stroke-width="5" vector-effect="non-scaling-stroke" :style="{cursor:eje==='x'?'ew-resize':'ns-resize'}"
      @pointerdown.prevent="svg!.setPointerCapture($event.pointerId); previa=lista"/>
  </svg>
  <label class="fila">Nicho activo
    <select :value="claveNicho(actual)" @change="emit('elegir',Number(($event.target as HTMLSelectElement).value))">
      <option v-for="n in lista" :key="claveNicho(n)" :value="claveNicho(n)">{{ codigo(n) }}</option>
    </select>
  </label>
  <label v-for="(nombre,k) in campos" :key="k">{{ nombre }} (cm)
    <input :id="'nicho-'+k" inputmode="decimal" :value="texto(vista(actual)[k])" @change="editar(k,$event.target as HTMLInputElement)" @keydown.enter.prevent="($event.target as HTMLInputElement).blur()">
  </label>
  <small v-if="error" role="alert">{{ error }}</small>
  <button type="button" @click="cambiarForma('x')">Dividir verticalmente</button>
  <button type="button" @click="cambiarForma('z')">Dividir horizontalmente</button>
  <template v-if="vecino">
    <label class="fila">Vecino para unir o mover el divisor
      <select :value="claveNicho(vecino)" @change="otra=Number(($event.target as HTMLSelectElement).value)">
        <option v-for="n in vecinos" :key="claveNicho(n)" :value="claveNicho(n)">{{ codigo(n) }}</option>
      </select>
    </label>
    <label class="fila">Divisor desde {{ eje==='x'?'la izquierda':'la base' }} (cm)
      <input id="nicho-divisor" inputmode="decimal" :value="texto(limite)" @change="editarDivisor($event.target as HTMLInputElement)" @keydown.enter.prevent="($event.target as HTMLInputElement).blur()">
    </label>
    <small>Mové la línea azul o editá el divisor para cambiar ambos nichos.</small>
    <button type="button" class="fila" @click="cambiarForma(vecino)">Unir nichos</button>
  </template>
  <small>Dividir o unir reemplaza los códigos afectados. Si hay stock, movelo antes de guardar.</small>
  <button type="button" class="fila" @click="emit('cambiar',null,ultimo)">Volver a uniforme</button>
</template>
<style scoped>
.fila,svg,h3,small {grid-column:1/-1}
svg {width:100%;height:14rem;touch-action:none;cursor:pointer}
input,select,button {width:100%;box-sizing:border-box;font:inherit;background:white;color:inherit;border:1px solid #bdcdd8;border-radius:6px;padding:.45rem}
button {cursor:pointer}
button:hover {background:#fff3dc}
[role=alert] {color:#ad251c}
</style>
