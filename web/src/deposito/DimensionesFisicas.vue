<script setup lang="ts">
import InputText from 'primevue/inputtext'
import type { MuebleFisico } from './modelo'

defineProps<{ pieza: MuebleFisico }>()
const campos = [
  { clave: 'ancho', id: 'e-ancho', etiqueta: 'Largo total (m)' },
  { clave: 'alto', id: 'e-alto', etiqueta: 'Alto total (m)' },
  { clave: 'profundidad', id: 'e-prof', etiqueta: 'Profundidad (m)' },
] as const
const emit = defineEmits<{ editar: [clave: typeof campos[number]['clave'], input: HTMLInputElement] }>()
</script>

<template>
  <div v-for="campo in campos" :key="campo.clave" class="campo">
    <label :for="campo.id">{{ campo.etiqueta }}</label>
    <InputText :id="campo.id" inputmode="decimal" :model-value="String(pieza[campo.clave]).replace('.', ',')"
      @change="emit('editar', campo.clave, $event.target as HTMLInputElement)" />
  </div>
</template>
<style scoped>
label { font-size: .85rem; }
.p-inputtext { width: 100%; padding: .45rem .6rem; }
</style>
