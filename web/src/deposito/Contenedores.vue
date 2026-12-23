<script setup lang="ts">
import { computed,ref,watch } from 'vue'
import { claveDestino,errorContenedores,huecos,mismo,type Contenedor,type Destino } from './contenedores'
import { nuevoId,type Documento,type Estanteria } from './modelo'

const props=defineProps<{ documento:Documento; pieza:Estanteria; nivel:number; posicion:number; editable:boolean }>()
const emit=defineEmits<{ cambiar:[lista:Contenedor[]] }>()
const lista=computed(()=>props.documento.contenedores ?? [])
const espacios=computed(()=>props.documento.estanterias.flatMap(huecos))
const porClave=computed(()=>new Map(espacios.value.map(h=>[claveDestino(h.destino),h])))
const elegida=ref('')
const original=computed(()=>lista.value.find(c=>c.id===elegida.value))
const inicio=computed(()=>espacios.value.find(h=>h.destino.estanteriaId===props.pieza.id &&
  h.destino.nivel===props.nivel && h.destino.posicion===props.posicion) ??
  espacios.value.find(h=>h.destino.estanteriaId===props.pieza.id))
const crear=():Contenedor=>({id:nuevoId(),codigo:'',tipo:'Cajon',destino:inicio.value?.destino ?? null,
  ancho:0,alto:0,fondo:0,x:0,z:0,apilable:false,conStock:false})
const borrador=ref(crear())
const error=ref('')
const campos={ancho:'Ancho',alto:'Alto',fondo:'Fondo',x:'Desde la izquierda',z:'Desde la base'}
const fmt=(v:number)=>v.toLocaleString('es-AR',{maximumFractionDigits:5})
const activo=computed(()=>porClave.value.get(claveDestino(borrador.value.destino)))
const nombre=(d:Destino|null)=>porClave.value.get(claveDestino(d))?.codigo ?? (d?'Sin destino válido':'Retirado')
const presentes=computed(()=>lista.value.filter(c=>activo.value && c.destino && mismo(c.destino,activo.value.destino)))
const otros=computed(()=>presentes.value.filter(c=>c.id!==elegida.value))
const elegir=(id:string)=>{
  elegida.value=id
  borrador.value=original.value?{...original.value}:crear()
  error.value=''
}
watch(original,c=>{ if(c || elegida.value) elegir(c?.id ?? '') })
watch(inicio,h=>{ if(!original.value && !borrador.value.codigo) borrador.value.destino=h?.destino ?? null })
function destino(clave:string){
  borrador.value.destino=porClave.value.get(clave)?.destino ?? null
  borrador.value.x=borrador.value.z=0
  error.value=''
}
function aplicar(retirar=false){
  const c={...borrador.value,codigo:borrador.value.codigo.trim().toUpperCase()}
  if(retirar) Object.assign(c,original.value,{destino:null,x:0,z:0})
  const propuesta=original.value ? lista.value.map(p=>p.id===c.id?c:p) : [...lista.value,c]
  error.value=errorContenedores(propuesta,espacios.value) ?? ''
  if(props.documento.zonas.some(z=>z.codigo.toUpperCase()===c.codigo)) error.value='El código ya pertenece a una zona.'
  if(error.value) return
  emit('cambiar',propuesta)
  elegida.value=c.id
}
function medir(k:keyof typeof campos,e:Event){
  const s=(e.target as HTMLInputElement).value.trim()
  borrador.value[k]=s?Number(s.replace(',','.')):NaN
}
</script>
<template>
  <details class="moviles ancho">
    <summary>Contenedores removibles · {{ lista.length }}</summary>
    <div class="interior">
      <label class="fila">Contenedor
        <select id="ct-elegir" :value="elegida" @change="elegir(($event.target as HTMLSelectElement).value)">
          <option value="">Nuevo contenedor</option>
          <option v-for="c in lista" :key="c.id" :value="c.id">{{ c.codigo }} · {{ nombre(c.destino) }} · {{ c.conStock?'Con stock':'Vacío' }}</option>
        </select>
      </label>
      <label>Tipo<select id="ct-tipo" v-model="borrador.tipo" :disabled="!!original">
        <option value="Cajon">Cajón</option><option value="Contenedor">Contenedor</option>
      </select></label>
      <label>Código de barras<input id="ct-codigo" v-model="borrador.codigo" maxlength="20" placeholder="CT-001" :disabled="!!original"></label>
      <label class="fila">Ubicación
        <select id="ct-destino" :value="claveDestino(borrador.destino)" @change="destino(($event.target as HTMLSelectElement).value)">
          <option value="">Retirado del plano</option>
          <option v-for="h in espacios" :key="claveDestino(h.destino)" :value="claveDestino(h.destino)">{{ h.codigo }}</option>
        </select>
      </label>
      <template v-if="activo">
        <small class="fila">{{ fmt(activo.ancho) }} × {{ fmt(activo.alto) }} × {{ fmt(activo.fondo) }} cm · {{ presentes.length }} en este espacio</small>
        <svg class="fila" :viewBox="[0,0,activo.ancho,activo.alto].join(' ')" aria-label="Vista frontal del nicho">
          <rect :width="activo.ancho" :height="activo.alto" fill="#e9ebe9" stroke="#435964"/>
          <rect v-for="c in presentes" :key="c.id" :x="c.x" :y="activo.alto-c.z-c.alto" :width="c.ancho" :height="c.alto"
            :fill="c.conStock?'#176e67':'#9caebd'" stroke="white" vector-effect="non-scaling-stroke" @click="elegir(c.id)">
            <title>{{ c.codigo }} · {{ c.conStock?'Con stock':'Vacío' }}</title>
          </rect>
          <rect v-if="borrador.ancho>0 && borrador.alto>0 && Number.isFinite(borrador.x+borrador.z)" :x="borrador.x" :y="activo.alto-borrador.z-borrador.alto"
            :width="borrador.ancho" :height="borrador.alto" fill="#df7d2433" stroke="#bf5707" vector-effect="non-scaling-stroke" stroke-width="2" pointer-events="none"/>
        </svg>
        <small class="fila">Verde con stock · Gris vacío · Naranja en edición</small>
      </template>
      <template v-for="(etiqueta,k) in campos" :key="k">
        <label v-if="activo || (k!=='x' && k!=='z')">{{ etiqueta }} (cm)
          <input :id="'ct-'+k" inputmode="decimal" :value="Number.isFinite(borrador[k]) && (borrador[k] || k==='x'||k==='z') ? String(borrador[k]).replace('.',',') : ''" @change="medir(k,$event)">
        </label>
      </template>
      <label class="fila"><input type="checkbox" v-model="borrador.apilable"> Permitir apilamiento</label>
      <template v-if="activo && otros.length">
        <button type="button" @click="borrador.x=Math.max(...otros.map(c=>c.x+c.ancho)); borrador.z=0">Al lado</button>
        <select aria-label="Apilar sobre" :value="''" @change="(e)=>{const b=otros.find(c=>c.id===(e.target as HTMLSelectElement).value); if(b){borrador.x=b.x;borrador.z=b.z+b.alto}}">
          <option value="">Apilar sobre…</option>
          <option v-for="c in otros" :key="c.id" :value="c.id" :disabled="!c.apilable">{{ c.codigo }}</option>
        </select>
      </template>
      <small class="fila" role="alert" v-if="error">{{ error }}</small>
      <button type="button" class="fila principal" @click="aplicar()">{{ original?'Aplicar cambios':'Agregar contenedor' }}</button>
      <button v-if="original" type="button" @click="elegir('')">Nuevo</button>
      <button v-if="original?.destino" type="button" @click="aplicar(true)">Retirar</button>
      <small class="fila">Guardá el plano para confirmar. Retirar conserva el código y la mercadería. Usá Stock para registrar el contenido.</small>
    </div>
  </details>
</template>
<style scoped>
.moviles {grid-column:1/-1;border-block:1px solid #ccd6da;padding:.7rem 0}
summary {cursor:pointer;font-weight:600}
.interior {display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:.55rem;margin-top:.6rem}
.fila {grid-column:1/-1}
svg {width:100%;height:10rem;cursor:pointer}
input:not([type=checkbox]),select,button {width:100%;padding:.45rem;background:white;border:1px solid #bdcdd8;border-radius:6px;font:inherit;color:inherit}
button {cursor:pointer}
.principal {background:#176e67;color:white}
[role=alert] {color:#aa2812}
</style>
