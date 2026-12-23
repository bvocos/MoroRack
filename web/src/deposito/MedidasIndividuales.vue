<script setup lang="ts">
import { computed } from 'vue'
import EditorNichos from './EditorNichos.vue'
import type { Nicho } from './nichos'
import InputText from 'primevue/inputtext'
import type { Estanteria } from './modelo'
import { tramosDe, type MedidasUtiles } from './modulosRack'
import { conCajones, ficha } from './mobiliario'

const props = defineProps<{
  clave?: number
  indice: number
  pieza: Estanteria
  nivel: number
  posicion: number
  campos: readonly { clave: keyof MedidasUtiles; etiqueta: string; id: string }[]
  editable: boolean
}>()
const emit = defineEmits<{
  elegir: [clave:number]
  nichos: [lista:Nicho[]|null,ultimo:number]
  tramo: [indice:number]
  seleccionar: [nivel: number, posicion: number]
  editar: [campo: keyof MedidasUtiles, input: HTMLInputElement]
}>()
const tramos = computed(() => tramosDe(props.pieza))
const actual = computed(()=>tramos.value[props.indice]!)
const ajuste = computed(() => actual.value.ajustes.find(a => a.nivel === props.nivel && a.posicion === props.posicion))
const texto = (n?: number | null) => n == null ? '' : String(n).replace('.', ',')
const color = computed(() => conCajones(props.pieza) ? '#282e34' : ficha(props.pieza).estructura === 'metal' ? '#8ea5aa' : '#e0e4df')
</script>

<template>
  <section class="individual">
    <EditorNichos v-if="pieza.distribucion?.nichos" :pieza="pieza" :clave="clave ?? 0" :editable="editable"
      @elegir="emit('elegir',$event)" @cambiar="(lista,ultimo)=>emit('nichos',lista,ultimo)" />
    <template v-else>
    <h3>Medidas individuales</h3>
    <svg :viewBox="[0, 0, pieza.ancho, pieza.alto].join(' ')" role="img" aria-label="Vista frontal del mueble">
      <rect :width="pieza.ancho" :height="pieza.alto" fill="#fff" stroke="#566963" vector-effect="non-scaling-stroke" />
      <g v-for="t in tramos" :key="t.indice" :transform="'translate('+t.x+' 0)'">
      <g v-for="n in t.niveles" :key="n.nivel">
        <rect v-for="(c,i) in n.espacios" :key="i" :x="pieza.ancho / 2 + c.x - c.anchoDibujo / 2"
          :y="pieza.alto - n.z - c.altoDibujo" :width="c.anchoDibujo" :height="c.altoDibujo"
          :fill="indice === t.indice && nivel === n.nivel && (!posicion || posicion === i+1) ? '#b05a17' : color"
          stroke="white" vector-effect="non-scaling-stroke" :class="{ interactivo: editable }"
          @click="editable && (emit('tramo',t.indice), emit('seleccionar', n.nivel, i+1))">
          <title>Nivel {{ n.nivel }}, espacio {{ i+1 }}</title>
        </rect>
        <line v-if="pieza.distribucion?.tramos" :x1="(pieza.ancho-t.ancho)/2" :x2="(pieza.ancho+t.ancho)/2" :y1="pieza.alto-n.z" :y2="pieza.alto-n.z" stroke="#435964" stroke-width="5" vector-effect="non-scaling-stroke" class="interactivo" @click="emit('tramo',t.indice); emit('seleccionar',n.nivel,0)" />
      </g>
      <rect v-if="pieza.distribucion?.tramos" :x="(pieza.ancho-t.ancho)/2" :width="t.ancho" :height="pieza.alto" fill="none" :stroke="indice===t.indice?'#ef8616':'#263635'" stroke-width="3" vector-effect="non-scaling-stroke" class="borde" @click="emit('tramo',t.indice)" />
      </g>
    </svg>
    <div class="campo"><label for="nivel-rack">Nivel</label>
      <select id="nivel-rack" class="lista" :value="nivel" @change="emit('seleccionar', Number(($event.target as HTMLSelectElement).value), posicion)">
        <option v-for="n in actual.niveles.length" :key="n" :value="n">Nivel {{ n }}</option>
      </select>
    </div>
    <div class="campo"><label for="espacio-rack">Aplicar a</label>
      <select id="espacio-rack" class="lista" :value="posicion" @change="emit('seleccionar', nivel, Number(($event.target as HTMLSelectElement).value))">
        <option :value="0">Nivel completo</option>
        <option v-for="n in actual.niveles[nivel-1]?.espacios.length" :key="n" :value="n">Espacio {{ n }}</option>
      </select>
    </div>
    <div v-for="u in campos" :key="[pieza.id, nivel, posicion, u.clave].join('-')" class="campo">
      <label :for="'individual-' + u.id">{{ u.etiqueta }}</label>
      <InputText :id="'individual-' + u.id" inputmode="decimal" :model-value="texto(ajuste?.[u.clave])"
        placeholder="Heredado" @change="emit('editar', u.clave, $event.target as HTMLInputElement)" />
    </div>
    <small>Elegí un espacio en la vista frontal o con los selectores. Dejá vacía la medida para volver a usar la del nivel o del mueble.</small>
    </template>
  </section>
</template>

<style scoped>
.individual { display: grid; grid-column: 1 / -1; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: .6rem; }
h3, small, svg { grid-column: 1 / -1; }
h3 { margin: .3rem 0 0; font-size: .95rem; border-top: 1px solid var(--linea); padding-top: .6rem; }
svg { width: 100%; height: 9rem; }
.borde { cursor:pointer; pointer-events:stroke; }
.interactivo { cursor: pointer; }
.interactivo:hover { fill: #d99151; }
label { font-size: .85rem; }
.p-inputtext, .lista { width: 100%; padding: .45rem .6rem; }
.lista { background: #fff; border: 1px solid #cbd5e1; border-radius: 6px; color: inherit; font: inherit; }
</style>
