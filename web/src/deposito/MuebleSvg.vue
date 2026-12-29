<script setup lang="ts">
import { equipos } from './estaciones'
import { computed, onMounted, ref, watch } from 'vue'
import { accesoDe } from './acceso'
import { tramosDe } from './modulosRack'
import { almacena, ficha, tipoDe, conCajones } from './mobiliario'
import { codigoEstanteria, type Estanteria } from './modelo'

const props = defineProps<{ ocupacion?:string; pieza: Estanteria; nivel: number; trazo: number; pixelEtiqueta: number; color: string }>()
const e = computed(() => props.pieza)
const tramos = computed(() => almacena(e.value) ? tramosDe(e.value) : [])
const celdas = computed(() => e.value.distribucion?.nichos
  ? [] : tramos.value.flatMap(t => t.niveles[props.nivel-1]?.espacios.map(c=>({...c,x:c.x+t.x})) ?? []))
const mesa = computed(() => e.value.mueble?.tipo === 'Mesa' ? e.value.mueble : null)
const acceso = computed(() => accesoDe(e.value))
const metal = computed(() => ficha(e.value).estructura === 'metal')
const base = computed(() => mesa.value?.colorSuperficie ?? (metal.value ? props.color : '#faf9f4'))
const codigo = computed(() => codigoEstanteria(e.value))

// Medidas en píxeles CSS. El SVG mide los textos sin la transformación de zoom.
// Ocultar las caras con visibility conserva sus medidas al alejar el plano.
const rotulo = ref<SVGTextElement>()
const caras = ref<SVGTextElement[]>([])
const medidas = ref({ ancho: 0, alto: 0, cara: 0 })
function medirTextos() {
  if (!rotulo.value) return
  const { width, height } = rotulo.value.getBBox()
  medidas.value = { ancho: width, alto: height, cara: Math.max(0, ...caras.value.map(t => t.getBBox().width)) }
}

// Medir sólo al cambiar el contenido o cargar la fuente. El zoom no realimenta el cálculo.
onMounted(() => {
  medirTextos()
  if (document.fonts.status === 'loading') void document.fonts.ready.then(medirTextos)
})
watch([codigo, () => acceso.value?.pasilloB], medirTextos, { flush: 'post' })

const altoCara = 16
const radio = 4
const margen = 5 + 1 // semilado del tirador más un píxel de separación
const etiqueta = computed(() => {
  const { ancho, profundidad, rotacion } = e.value
  const w = ancho / props.pixelEtiqueta
  const h = profundidad / props.pixelEtiqueta
  const m = medidas.value
  const vertical = profundidad > ancho
  const largoTexto = (vertical ? m.alto : m.ancho) + 2 // incluye el halo blanco
  const altoTexto = (vertical ? m.ancho : m.alto) + 2
  const escala = Math.min(1, w / largoTexto, h / altoTexto)
  const anchoCara = Math.ceil(m.cara) + 2 * radio
  const centroCara = h / 2 - margen - altoCara / 2
  const mostrar = m.cara > 0 && w >= anchoCara + 2 * margen &&
    centroCara - altoCara / 2 >= altoTexto * escala / 2 + 1
  // Mantener la lectura derecha aun cuando el mueble esté invertido.
  const enderezar = (angulo: number) => {
    const grados = ((angulo % 360) + 360) % 360
    return grados > 90 && grados < 270 ? 180 : 0
  }
  const eje = vertical ? -90 : 0
  return { escala, anchoCara, centroCara, mostrar, giro: eje + enderezar(rotacion + eje), giroCara: enderezar(rotacion) }
})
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
        <g v-for="lado in [1,-1]" :key="lado" :visibility="etiqueta.mostrar ? 'visible' : 'hidden'"
          :transform="`scale(${pixelEtiqueta}) translate(0 ${lado * etiqueta.centroCara}) rotate(${etiqueta.giroCara})`">
          <rect :x="-etiqueta.anchoCara/2" :y="-altoCara/2" :width="etiqueta.anchoCara" :height="altoCara"
            :rx="radio" :fill="lado === 1 ? '#1d2a26' : '#1656aa'" />
          <text ref="caras" text-anchor="middle" dominant-baseline="central" font-size="11" fill="white">{{ lado === 1 ? 'A · '+e.pasillo : 'B · '+acceso.pasilloB }}</text>
        </g>
      </g>
      <text ref="rotulo" text-rendering="geometricPrecision" text-anchor="middle" dominant-baseline="central" font-size="1em"
        font-weight="700" fill="#152220" stroke="#fff" paint-order="stroke" stroke-width="2"
        :transform="`rotate(${etiqueta.giro}) scale(${pixelEtiqueta * etiqueta.escala})`">{{ codigo }}</text>
    </g>
  </g>
</template>
