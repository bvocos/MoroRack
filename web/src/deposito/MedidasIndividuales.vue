<script setup lang="ts">
import { computed } from 'vue'
import InputText from 'primevue/inputtext'
import type { Estanteria } from './modelo'
import { distribuir, type MedidasUtiles } from './modulosRack'
import { conCajones, ficha } from './mobiliario'

const props = defineProps<{
  pieza: Estanteria
  nivel: number
  posicion: number
  campos: readonly { clave: keyof MedidasUtiles; etiqueta: string; id: string }[]
  editable: boolean
}>()
const emit = defineEmits<{
  seleccionar: [nivel: number, posicion: number]
  editar: [campo: keyof MedidasUtiles, input: HTMLInputElement]
}>()
const celdas = computed(() => distribuir(props.pieza).niveles)
const ajuste = computed(() => props.pieza.distribucion?.ajustes.find(a => a.nivel === props.nivel && a.posicion === props.posicion))
const texto = (n?: number | null) => n == null ? '' : String(n).replace('.', ',')
const color = computed(() => conCajones(props.pieza) ? '#282e34' : ficha(props.pieza).estructura === 'metal' ? '#8ea5aa' : '#e0e4df')
</script>

<template>
  <section class="individual">
    <h3>Medidas individuales</h3>
    <svg :viewBox="[0, 0, pieza.ancho, pieza.alto].join(' ')" role="img" aria-label="Vista frontal del mueble">
      <rect :width="pieza.ancho" :height="pieza.alto" fill="#fff" stroke="#566963" vector-effect="non-scaling-stroke" />
      <g v-for="n in celdas" :key="n.nivel">
        <rect v-for="(c,i) in n.espacios" :key="i" :x="pieza.ancho / 2 + c.x - c.anchoDibujo / 2"
          :y="pieza.alto - n.z - c.altoDibujo" :width="c.anchoDibujo" :height="c.altoDibujo"
          :fill="nivel === n.nivel && (!posicion || posicion === i+1) ? '#b05a17' : color"
          stroke="white" vector-effect="non-scaling-stroke" :class="{ interactivo: editable }"
          @click="editable && emit('seleccionar', n.nivel, i+1)">
          <title>Nivel {{ n.nivel }}, espacio {{ i+1 }}</title>
        </rect>
      </g>
    </svg>
    <div class="campo"><label for="nivel-rack">Nivel</label>
      <select id="nivel-rack" class="lista" :value="nivel" @change="emit('seleccionar', Number(($event.target as HTMLSelectElement).value), posicion)">
        <option v-for="n in pieza.niveles" :key="n" :value="n">Nivel {{ n }}</option>
      </select>
    </div>
    <div class="campo"><label for="espacio-rack">Aplicar a</label>
      <select id="espacio-rack" class="lista" :value="posicion" @change="emit('seleccionar', nivel, Number(($event.target as HTMLSelectElement).value))">
        <option :value="0">Nivel completo</option>
        <option v-for="n in pieza.posicionesPorNivel" :key="n" :value="n">Espacio {{ n }}</option>
      </select>
    </div>
    <div v-for="u in campos" :key="[pieza.id, nivel, posicion, u.clave].join('-')" class="campo">
      <label :for="'individual-' + u.id">{{ u.etiqueta }}</label>
      <InputText :id="'individual-' + u.id" inputmode="decimal" :model-value="texto(ajuste?.[u.clave])"
        placeholder="Heredado" @change="emit('editar', u.clave, $event.target as HTMLInputElement)" />
    </div>
    <small>Elegí un espacio en la vista frontal o con los selectores. Dejá vacía la medida para volver a usar la del nivel o del mueble.</small>
  </section>
</template>

<style scoped>
.individual { display: grid; grid-column: 1 / -1; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: .6rem; }
h3, small, svg { grid-column: 1 / -1; }
h3 { margin: .3rem 0 0; font-size: .95rem; border-top: 1px solid var(--linea); padding-top: .6rem; }
svg { width: 100%; height: 9rem; }
.interactivo { cursor: pointer; }
.interactivo:hover { fill: #d99151; }
label { font-size: .85rem; }
.p-inputtext, .lista { width: 100%; padding: .45rem .6rem; }
.lista { background: #fff; border: 1px solid #cbd5e1; border-radius: 6px; color: inherit; font: inherit; }
</style>
