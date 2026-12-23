<script setup lang="ts">
import InputText from 'primevue/inputtext'
import type { MuebleFisico } from './modelo'

import { anclas, nombreAncla, type Ancla } from './redimension'

defineProps<{ pieza: MuebleFisico; ancla: Ancla; limite?: string | null; modificando: boolean }>()
const campos = [
  { clave: 'ancho', id: 'e-ancho', etiqueta: 'Largo total (m)' },
  { clave: 'alto', id: 'e-alto', etiqueta: 'Alto total (m)' },
  { clave: 'profundidad', id: 'e-prof', etiqueta: 'Profundidad (m)' },
] as const
const emit = defineEmits<{ fijar: [ancla: Ancla]; editar: [clave: typeof campos[number]['clave'], input: HTMLInputElement] }>()
</script>

<template>
  <div class="referencia">
    <div class="anclas" role="group" aria-label="Anclaje del mueble">
      <button v-for="(p,i) in anclas" :key="i" type="button" :aria-label="nombreAncla(p)" :title="nombreAncla(p)"
        :aria-pressed="ancla.x === p.x && ancla.y === p.y" :disabled="modificando" @click="emit('fijar', p)" />
    </div>
    <div><strong>Punto fijo · {{ nombreAncla(ancla) }}</strong>
      <small :class="{ limite }">{{ limite || 'Elegí el lado apoyado. El anclaje gira con el mueble.' }}</small>
    </div>
  </div>
  <div v-for="campo in campos" :key="campo.clave" class="campo">
    <label :for="campo.id">{{ campo.etiqueta }}</label>
    <InputText :id="campo.id" inputmode="decimal" :readonly="modificando" :model-value="String(modificando ? +pieza[campo.clave].toFixed(6) : pieza[campo.clave]).replace('.', ',')"
      @change="emit('editar', campo.clave, $event.target as HTMLInputElement)" />
  </div>
</template>
<style scoped>
.referencia { grid-column: 1 / -1; display: flex; align-items: center; gap: .75rem; font-size: .85rem; }
small { display: block; font-size: .8rem; margin-top: .25rem; }
.limite { color: #a54105; font-weight: bold; }
.anclas { display: grid; grid-template-columns: repeat(3, 24px); gap: 2px; }
.anclas button { height: 24px; border: 1px solid #bdcfc9; border-radius: 4px; cursor: pointer; background: #f1f6f5; color: #49645d; }
.anclas button::before { content: ''; display: block; margin: auto; width: 7px; height: 7px; background: currentColor; border-radius: 50%; }
.anclas button[aria-pressed=true] { background: #006b68; color: #ffcb7c; border-color: #006b68; }
label { font-size: .85rem; }
.p-inputtext { width: 100%; padding: .45rem .6rem; }
</style>
