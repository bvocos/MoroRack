<script setup lang="ts">
import { computed } from 'vue'
import type { Estanteria } from './modelo'
import { anclas, cursor, nombreAncla, type Ancla, type PreviaTamano } from './redimension'

const props = defineProps<{ pieza: Estanteria; pixel: number; fija: Ancla; previa?: PreviaTamano | null }>()
const color = computed(() => props.previa?.limite ? '#b54708' : '#006b68')
const metros = (n: number) => n.toLocaleString('es-AR', { maximumFractionDigits: 4 })
const texto = computed(() => [
  metros(props.pieza.ancho) + ' × ' + metros(props.pieza.profundidad) + ' m',
  props.previa?.limite,
].filter(Boolean).join(' · '))
</script>

<template>
  <g :transform="`translate(${pieza.x} ${pieza.y}) rotate(${pieza.rotacion})`" :stroke="color" :stroke-width="2 * pixel">
    <rect :x="-pieza.ancho/2" :y="-pieza.profundidad/2" :width="pieza.ancho" :height="pieza.profundidad"
      fill="none" pointer-events="none" :stroke-dasharray="4 * pixel" />
    <g v-for="(a,i) in anclas" :key="i" :transform="`translate(${a.x*pieza.ancho/2} ${a.y*pieza.profundidad/2})`">
      <g v-if="a.x || a.y" :data-tamano="i" :style="{ cursor: cursor(a, pieza.rotacion) }">
        <title>Redimensionar · {{ nombreAncla(a) }}</title>
        <rect :x="-9*pixel" :y="-9*pixel" :width="18*pixel" :height="18*pixel" fill="transparent" stroke="none" />
        <rect :x="-5*pixel" :y="-5*pixel" :width="10*pixel" :height="10*pixel" fill="white" :rx="2*pixel" />
      </g>
      <circle v-if="a.x === fija.x && a.y === fija.y" :r="4*pixel" fill="#ffb454" stroke="#743505" pointer-events="none" />
    </g>
    <g v-if="previa" :transform="`rotate(${-pieza.rotacion}) scale(${pixel})`" pointer-events="none" stroke="none">
      <rect :x="-texto.length*3.8-9" :width="texto.length*7.6+18" y="-37" height="24" rx="5" :fill="color" />
      <text text-anchor="middle" y="-21" font-size="12" font-weight="600" fill="white">{{ texto }}</text>
    </g>
  </g>
</template>
