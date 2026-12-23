<script setup lang="ts">
import { equipos } from './estaciones'
import { computed } from 'vue'
import { accesoDe } from './acceso'
import { tramosDe } from './modulosRack'
import { almacena, ficha, tipoDe, conCajones } from './mobiliario'
import { codigoEstanteria, type Estanteria } from './modelo'

const props = defineProps<{ ocupacion?:string; pieza: Estanteria; nivel: number; trazo: number; color: string }>()
const e = computed(() => props.pieza)
const tramos = computed(() => almacena(e.value) ? tramosDe(e.value) : [])
const celdas = computed(() => e.value.distribucion?.nichos
  ? [] : tramos.value.flatMap(t => t.niveles[props.nivel-1]?.espacios.map(c=>({...c,x:c.x+t.x})) ?? []))
const mesa = computed(() => e.value.mueble?.tipo === 'Mesa' ? e.value.mueble : null)
const acceso = computed(() => accesoDe(e.value))
const metal = computed(() => ficha(e.value).estructura === 'metal')
const base = computed(() => mesa.value?.colorSuperficie ?? (metal.value ? props.color : '#faf9f4'))
const codigo = computed(() => codigoEstanteria(e.value))
</script>

<template>
  <g :data-tipo="tipoDe(e)">
    <title>{{ ficha(e).nombre }} · {{ codigo }}</title>
    <rect class="huella" :x="-e.ancho / 2" :y="-e.profundidad / 2" :width="e.ancho" :height="e.profundidad"
      :fill="base" :fill-opacity="metal ? 0.6 : 1" stroke="#263635" :stroke-width="trazo * 1.5" />
    <g pointer-events="none">
      <template v-if="mesa">
        <rect v-if="mesa.estanteInferior" :x="-e.ancho * .45" :y="-e.profundidad * .40" :width="e.ancho * .9"
          :height="e.profundidad * .8" fill="none" stroke="white" stroke-dasharray=".09 .05" :stroke-width="trazo" />
        <path v-if="!mesa.superficie || mesa.superficie==='Tapizada'" :d="'M 0 ' + (-e.profundidad / 2) + ' v ' + e.profundidad" stroke="#fff" :stroke-width="e.ancho * .015" />
        <g v-if="mesa.superficie==='Madera'" opacity=".38">
          <path v-for="i in 5" :key="i" :d="'M '+(-e.ancho/2)+' '+(e.profundidad*(i/6-.5))+' h '+e.ancho" stroke="#713911" :stroke-width="trazo"/>
        </g>
        <rect v-if="mesa.estanteSuperior" :x="-e.ancho/2" :y="-e.profundidad/2" :width="e.ancho" :height="e.profundidad/2" fill="#fff" fill-opacity=".32" stroke="#364154" :stroke-width="trazo"/>
        <g v-for="(a,i) in mesa.accesorios" :key="i" :data-equipo="a.tipo" :transform="'translate('+a.x+' '+a.y+') rotate('+a.rotacion+')'">
          <rect :x="-a.ancho/2" :y="-a.profundidad/2" :width="a.ancho" :height="a.profundidad" :fill="equipos[a.tipo][3]" stroke="white" :stroke-dasharray="a.apoyo==='Inferior'?'.04 .02':undefined" :stroke-width="trazo"/>
          <text text-anchor="middle" dominant-baseline="central" fill="white" :font-size="Math.min(a.ancho,a.profundidad)*.72">{{a.tipo[0]}}</text>
        </g>
      </template>
      <g v-if="e.distribucion?.nichos">
        <rect v-for="n in e.distribucion.nichos" :key="n.nivel*100+n.posicion"
          :x="n.x/100-e.ancho/2" :width="n.ancho/100" :y="e.profundidad*(.5-(n.z+n.alto)/(e.alto*100))"
          :height="n.alto*e.profundidad/(e.alto*100)" fill="#d5d8d4" stroke="#faf9f4" :stroke-width="trazo"/>
      </g>
      <g v-for="(c, i) in celdas" :key="i">
        <rect :x="c.x - c.anchoDibujo * .47" :width="c.anchoDibujo * .94" :y="-e.profundidad * .41"
          :height="e.profundidad * .82" :fill="conCajones(e) ? '#1c212a' : metal ? '#45646a' : '#d5d8d4'" />
        <rect v-if="conCajones(e)" :x="c.x - c.anchoDibujo * .18" :width="c.anchoDibujo * .36"
          :y="e.profundidad * .24" :height="e.profundidad * .08" fill="#a6acb3" />
      </g>
      <line v-for="t in tramos.slice(1)" :key="t.indice" :x1="t.x-t.ancho/2" :x2="t.x-t.ancho/2" :y1="-e.profundidad/2" :y2="e.profundidad/2" stroke="#242f37" :stroke-width="trazo*3" />
      <template v-if="metal || mesa">
        <g v-for="x in [-1, 1]" :key="x">
          <rect v-for="y in [-1, 1]" :key="y" :x="(x * .46 - .035) * e.ancho" :y="(y * .4 - .08) * e.profundidad"
            :width="e.ancho * .07" :height="e.profundidad * .16" fill="#242f37" />
        </g>
      </template>
      <line :x1="-e.ancho / 2" :y1="e.profundidad / 2" :x2="e.ancho / 2" :y2="e.profundidad / 2" stroke="#1d2a26" :stroke-width="trazo * 3" />
      <rect v-if="ocupacion" data-ocupacion="mueble" :x="-e.ancho/2" :y="-e.profundidad/2" :width="e.ancho" :height="e.profundidad" :fill="ocupacion" opacity=".86"/>
      <g v-if="acceso" pointer-events="none">
        <line :x1="-e.ancho/2" :x2="e.ancho/2" :y1="-e.profundidad/2" :y2="-e.profundidad/2" stroke="#1656aa" :stroke-width="trazo*3" />
        <g v-for="lado in [1,-1]" :key="lado" :transform="`translate(${-e.ancho*.26} ${lado*e.profundidad/2}) scale(${trazo})`">
          <rect x="-19" y="-8" width="38" height="16" rx="4" :fill="lado === 1 ? '#1d2a26' : '#1656aa'" />
          <text text-anchor="middle" y="4" font-size="11" fill="white">{{ lado === 1 ? 'A · '+e.pasillo : 'B · '+acceso.pasilloB }}</text>
        </g>
      </g>
      <text text-anchor="middle" dominant-baseline="central" :font-size="Math.min(.28, e.ancho / 5.5, e.profundidad * .48)"
        font-weight="700" fill="#152220" stroke="#fff" paint-order="stroke" :stroke-width="trazo * 2"
        :transform="`rotate(${-e.rotacion})`">{{ codigo }}</text>
    </g>
  </g>
</template>
