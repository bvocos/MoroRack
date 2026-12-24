<script setup lang="ts">
import type { Configuracion } from './mobiliario'
defineProps<{ opciones?: Configuracion | null }>()
const emit = defineEmits<{ cambiar: [config: Configuracion] }>()
</script>

<template>
  <template v-if="opciones?.tipo === 'Mesa'">
    <label class="opcion">Color de la superficie
      <input id="color-mesa" type="color" :value="opciones.colorSuperficie"
        @change="emit('cambiar', { ...opciones, colorSuperficie: ($event.target as HTMLInputElement).value })" />
    </label>
    <label class="opcion">
      <input id="estante-inferior" type="checkbox" :checked="opciones.estanteInferior"
        @change="emit('cambiar', { ...opciones, estanteInferior: ($event.target as HTMLInputElement).checked })" />
      Estante inferior
    </label>
    <label class="opcion">
      <input id="estante-superior" type="checkbox" :checked="!!opciones.estanteSuperior"
        @change="emit('cambiar',{...opciones,estanteSuperior:($event.target as HTMLInputElement).checked})">
      Estante superior
    </label>
    <label class="opcion">Superficie
      <select id="superficie" :value="opciones.superficie??'Tapizada'"
        @change="emit('cambiar',{...opciones,superficie:($event.target as HTMLSelectElement).value as 'Lisa'|'Tapizada'|'Madera'})">
        <option>Tapizada</option><option>Lisa</option><option>Madera</option>
      </select>
    </label>
  </template>
  <template v-if="opciones?.tipo === 'Cajones'">
    <label class="opcion">
      <input id="mostrar-cajones" type="checkbox" :checked="opciones.mostrarCajones"
        @change="emit('cambiar', { ...opciones, mostrarCajones: ($event.target as HTMLInputElement).checked })" />
      Mostrar cajones negros
    </label>
    <small class="aviso">Los cajones son una referencia visual. No indican stock ni ocupación.</small>
  </template>
</template>

<style scoped>
.opcion, .aviso { grid-column: 1 / -1; display: flex; align-items: center; gap: .5rem; }
.opcion input[type=color] { margin-left: auto; cursor: pointer; }
</style>
