<script setup lang="ts">
import { ref } from 'vue'
import Button from 'primevue/button'
import Menu from 'primevue/menu'
import { catalogo, type TipoMueble } from './mobiliario'

const emit = defineEmits<{ crear: [tipo: TipoMueble] }>()
const menu = ref<InstanceType<typeof Menu>>()
const opciones = Object.values(catalogo).map(f => ({
  label: f.nombre, command: () => emit('crear', f.opciones.tipo),
}))
</script>

<template>
  <Button label="Mobiliario" icon="pi pi-plus" size="small" aria-haspopup="menu" @click="menu?.toggle($event)" />
  <Menu ref="menu" :model="opciones" popup />
</template>
