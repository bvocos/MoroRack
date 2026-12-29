<script setup lang="ts">
import { computed,ref,watch } from 'vue'
import Dialog from 'primevue/dialog'
import Button from 'primevue/button'
import { trazadoRaster } from './trazadoRaster'
import { escalaRaster,vectorizar } from './raster'
import { errorContorno,leerPuntos,limites } from './contorno'
import { errorHuecos } from './perimetro'
import { calibrarDxf } from './dxf'
import type { Punto } from './modelo'

const props=defineProps<{imagen:HTMLCanvasElement; planta:string; existentes:Punto[][]; paginas:number[]; pagina:number}>()
const emit=defineEmits<{cerrar:[]; aplicar:[Punto[],Punto[][]]; pagina:[number]}>()
const {width,height}=props.imagen
const pixeles=props.imagen.getContext('2d')!.getImageData(0,0,width,height)
const fondo=props.imagen.toDataURL()
const recorte=ref('')
function ampliar(){
  if(recorte.value){recorte.value='';return}
  const ps=exterior.value.puntos
  if(ps.length<3)return
  const xs=ps.map(p=>p.x),ys=ps.map(p=>p.y)
  const margen=Math.ceil(Math.max(width,height)*.025)
  const x=Math.max(0,Math.min(...xs)-margen),y=Math.max(0,Math.min(...ys)-margen)
  recorte.value=[x,y,Math.min(width,Math.max(...xs)+margen)-x,Math.min(height,Math.max(...ys)+margen)-y].join(' ')
}
const color=ref('#ff0000'), tolerancia=ref(80), cierre=ref(0), detalle=ref(Math.max(1,Math.round(Math.max(width,height)/360)))
const texto=ref(''), interiores=ref(''),metros=ref('')
const {exterior,herramienta,cerrado,ajuste,seleccion,historial,automatico,escribir,modificar,deshacer,
  insertar,eliminar,cerrar,ventana,zoom,posicion,iniciar,mover,terminar,cancelar}=trazadoRaster(texto,recorte,width,height)
const puntos=ref<Punto[]>([])
const inicioEscala=ref<Punto>()
const marcas=computed(()=>herramienta.value==='escala' && inicioEscala.value?[inicioEscala.value]:puntos.value)
function calibrar(){
  herramienta.value='escala'
  inicioEscala.value=undefined
}
function editarPerimetro(){
  herramienta.value='editar'
  automatico.value=false
  if(exterior.value.puntos.length<3)cerrado.value=false
}
const resultado=computed(()=>vectorizar(pixeles,color.value,tolerancia.value,cierre.value,detalle.value))
function detectar(){
  if(!resultado.value.puntos.length && exterior.value.puntos.length)return
  if(!automatico.value)historial.registrar({texto:texto.value,cerrado:cerrado.value})
  automatico.value=true
  cerrado.value=resultado.value.puntos.length>=3
  seleccion.value=-1
  escribir(resultado.value.puntos)
}
detectar()
watch([color,tolerancia,cierre,detalle],()=>{if(automatico.value)detectar()})
const huecos=computed(()=>interiores.value.trim()?interiores.value.trim().split(/\n\s*\n/).map(leerPuntos):[])
const escala=computed(()=>escalaRaster(puntos.value,Number(metros.value.replace(',','.'))))
const previo=computed(()=>{
  const linea=exterior.value.errores[0]?.linea
  if(linea)return {error:'Coordenadas inválidas en la línea '+linea+' del perímetro. Usá X;Y.'}
  const invalida=huecos.value.findIndex(h=>h.errores.length)
  if(invalida>=0)return {error:'Coordenadas inválidas en la exclusión '+(invalida+1)+'. Usá X;Y.'}
  const n=exterior.value.puntos.length
  if(n<3)return {error:automatico.value && resultado.value.aviso ? resultado.value.aviso : 'Hay '+n+' vértices. Agregá al menos '+(3-n)+' para cerrar el perímetro.'}
  if(!cerrado.value)return {error:'El perímetro está abierto. Tocá el primer vértice o elegí Cerrar polígono.'}
  if(herramienta.value==='escala' && inicioEscala.value)return {error:'Falta el segundo punto de calibración. Elegí un punto distinto del primero.'}
  if(puntos.value.length<2)return {error:'Faltan '+(2-puntos.value.length)+' puntos de calibración en la imagen.'}
  if(puntos.value[0]!.x===puntos.value[1]!.x && puntos.value[0]!.y===puntos.value[1]!.y)return {error:'Los dos puntos de calibración coinciden.'}
  if(!escala.value)return {error:'La distancia real debe ser un número mayor que cero.'}
  const {contorno,exclusiones}=calibrarDxf(exterior.value.puntos,huecos.value.map(h=>h.puntos),escala.value)
  const medidas=limites(contorno)
  const error=errorContorno(contorno)||errorHuecos({...medidas,contorno,exclusiones:[...props.existentes,...exclusiones]})
  return {contorno,exclusiones,medidas,error}
})
function tocar(p:Punto){
  const x=Math.min(width-1,Math.max(0,Math.floor(p.x)))
  const y=Math.min(height-1,Math.max(0,Math.floor(p.y)))
  if(herramienta.value==='color'){
    const i=4*(y*width+x)
    color.value='#'+Array.from(pixeles.data.slice(i,i+3),v=>v.toString(16).padStart(2,'0')).join('')
  }else if(herramienta.value==='escala'){
    const inicio=inicioEscala.value
    if(!inicio){inicioEscala.value={x,y};return}
    if(inicio.x===x && inicio.y===y)return
    puntos.value=[inicio,{x,y}]
    inicioEscala.value=undefined
    herramienta.value='editar'
  }
}
const coordenadas=(ps:Punto[])=>ps.map(p=>p.x+','+p.y).join(' ')
function confirmar(){
  const p=previo.value
  if(!p.error && p.contorno && p.exclusiones)emit('aplicar',p.contorno,p.exclusiones)
}
</script>
<template>
  <Dialog visible modal header="Vectorizar imagen" :style="{width:'min(96vw,58rem)',height:'92dvh',maxHeight:'96dvh'}" :content-style="{display:'flex',flexDirection:'column',overflow:'hidden',minHeight:'0'}" @update:visible="emit('cerrar')">
    <strong>Destino · {{planta}}</strong>
    <label v-if="paginas.length>1">Página escaneada
      <select :value="pagina" @change="emit('pagina',Number(($event.target as HTMLSelectElement).value))">
        <option v-for="n in paginas" :key="n">{{n}}</option>
      </select>
    </label>
    <div class="raster">
      <svg aria-label="Previsualización del perímetro" :viewBox="recorte || '0 0 '+width+' '+height" :style="{aspectRatio:width+'/'+height}" @pointerdown="iniciar" @pointermove="mover" @pointerup="terminar($event,tocar)" @pointercancel="cancelar" @wheel.prevent="zoom($event.deltaY>0?1.25:.8,posicion($event))">
        <image :href="fondo" :width="width" :height="height"/>
        <polyline v-if="!cerrado" :points="coordenadas(exterior.puntos)" stroke="#008574" fill="none"/>
        <polygon v-else :points="coordenadas(exterior.puntos)" stroke="#008574" fill="#00857426"/>
        <polygon v-for="(h,i) in huecos" :key="i" :points="coordenadas(h.puntos)" stroke="#cc5900" fill="#ff660044"/>
        <g v-if="herramienta==='editar'">
          <circle v-for="(p,i) in exterior.puntos" :key="i" :cx="p.x" :cy="p.y" :r="Math.max(ventana.w,ventana.h)/85"
            :fill="seleccion===i?'#e47616':i===0?'#00463b':'#008574'" stroke="white" vector-effect="non-scaling-stroke"/>
        </g>
        <polyline stroke-dasharray="5 3" :points="coordenadas(marcas)" stroke="#135ee0" fill="none"/>
        <circle v-for="(p,i) in marcas" :key="i" :cx="p.x" :cy="p.y" :r="Math.max(ventana.w,ventana.h)/100" fill="#135ee0"/>
      </svg>
      <div class="ajustes">
        <div class="controles">
          <Button size="small" icon="pi pi-search-plus" aria-label="Acercar" @click="zoom(.67)"/>
          <Button size="small" icon="pi pi-search-minus" aria-label="Alejar" @click="zoom(1.5)"/>
          <Button size="small" label="Desplazar" :outlined="herramienta!=='pan'" @click="herramienta='pan'"/>
          <Button size="small" aria-label="Deshacer" icon="pi pi-undo" :disabled="!historial.puedeDeshacer" @click="deshacer"/>
        </div>
        <div class="controles">
          <Button size="small" label="Trazado manual" @click="editarPerimetro"/>
          <Button v-if="exterior.puntos.length" size="small" text label="Nuevo perímetro" @click="modificar([],false)"/>
        </div>
        <template v-if="herramienta==='editar'">
          <small>Tocá para agregar o seleccionar. Arrastrá un vértice para moverlo. El primero cierra el perímetro.</small>
          <label class="ortogonal"><input v-model="ajuste" type="checkbox"/> Ajuste ortogonal</label>
          <div class="controles">
            <Button size="small" label="Insertar" :disabled="seleccion<0 || (!cerrado && seleccion===exterior.puntos.length-1)" @click="insertar"/>
            <Button size="small" label="Eliminar" :disabled="seleccion<0" @click="eliminar"/>
            <Button v-if="!cerrado" label="Cerrar polígono" size="small" :disabled="exterior.puntos.length<3" @click="cerrar"/>
          </div>
        </template>
        <Button v-if="!automatico" size="small" label="Volver a detección automática" @click="detectar();herramienta='color'"/>
        <div><Button label="Cuentagotas" size="small" :outlined="herramienta!=='color'" @click="herramienta='color'"/>
          <input aria-label="Color del perímetro" type="color" v-model="color"/></div>
        <Button size="small" text :disabled="!recorte && exterior.puntos.length<3" :label="recorte?'Ver página completa':'Ampliar perímetro'" @click="ampliar"/>
        <small><b style="color:#007460">Verde · perímetro</b> / <b style="color:#135ee0">Azul · calibración</b></small>
        <small v-if="!automatico">La detección queda en pausa para conservar tu trazado.</small>
        <label>Tolerancia cromática · {{tolerancia}}<input type="range" min="0" max="255" v-model.number="tolerancia"/></label>
        <label>Cerrar cortes · {{cierre}} px<input type="range" min="0" max="12" v-model.number="cierre"/></label>
        <label>Simplificación · {{detalle}} px<input type="range" min="1" max="25" v-model.number="detalle"/></label>
        <small v-if="automatico && resultado.aviso && exterior.puntos.length>=3" role="status">{{resultado.aviso}}</small>
        <Button size="small" :outlined="herramienta!=='escala'" :label="puntos.length===2?'Recalibrar':'Calibrar con dos puntos'" @click="calibrar"/>
        <small v-if="herramienta==='escala'">{{inicioEscala?'Tocá el segundo punto, distinto del primero.':'Tocá el primer punto de una medida conocida.'}}</small>
        <small aria-live="polite">Calibración · {{marcas.length}}/2 puntos · {{escala?'Escala lista':'Falta calibrar'}}</small>
        <label>Distancia real (m)<input v-model="metros" inputmode="decimal"/></label>
        <details><summary>Corregir vértices y exclusiones</summary>
          <small>Un punto X;Y por línea en píxeles. Separá exclusiones con una línea vacía. La escala se mantiene al editar.</small>
          <label>Vértices<textarea v-model="texto" @input="automatico=false;seleccion=-1" rows="5"/></label>
          <label>Exclusiones nuevas<textarea v-model="interiores" rows="4"/></label>
        </details>
      </div>
    </div>
    <template #footer>
      <div class="pie">
        <small v-if="exterior.puntos.length">Perímetro · {{cerrado?'Cerrado':'Abierto'}}</small>
        <strong>{{exterior.puntos.length}} vértices <span v-if="previo.medidas">· {{previo.medidas.ancho}} × {{previo.medidas.largo}} m</span></strong>
        <small id="estado-raster" role="status" :class="{pendiente:previo.error}">{{previo.error || 'Contorno listo para aplicar.'}}</small>
        <Button label="Aplicar contorno" aria-describedby="estado-raster" :disabled="!!previo.error" @click="confirmar"/>
      </div>
    </template>
  </Dialog>
</template>
<style scoped>
.pie{width:100%;display:flex;align-items:center;gap:.4rem;flex-wrap:wrap}
.pie small[role=status]{flex:1;min-width:8rem}
.raster{flex:1;min-height:0;display:grid;grid-template-rows:minmax(0,1fr);grid-template-columns:minmax(0,1fr) minmax(16rem,40%);gap:1rem;margin-top:.75rem}
svg{touch-action:none;user-select:none;width:100%;height:100%;min-height:0;object-fit:contain;cursor:crosshair;background:white}
polygon,polyline{stroke-width:2;vector-effect:non-scaling-stroke}
.ajustes,label{display:grid;gap:.35rem;min-width:0}
.ajustes{align-content:start;min-height:0;overflow-y:auto;overscroll-behavior:contain;padding:.25rem}
.pendiente{color:#873900;background:#fff5dd;padding:.5rem;border-radius:.35rem}
.ajustes .ortogonal{display:flex;align-items:center}
.ajustes div{flex-wrap:wrap;display:flex;align-items:center;gap:.6rem}
input,textarea{font:inherit;min-width:0}
summary{cursor:pointer}
@media(max-width:700px){.raster{grid-template-columns:100%;grid-template-rows:minmax(0,55fr) minmax(0,45fr);gap:.35rem}
.pie{display:grid;grid-template-columns:1fr auto;font-size:.85rem}

.pie :deep(button){grid-column:2;grid-row:1/3}
.pie strong{grid-column:1}
.pie small[role=status]{grid-column:1;grid-row:3}}
</style>
