<script setup lang="ts">
/** El encabezado de cada pantalla: qué es, una línea de qué hay para hacer y, a la derecha, sus acciones. */
defineProps<{ titulo: string; nota?: string }>()
</script>

<template>
  <header class="encabezado-pantalla">
    <div>
      <h1>{{ titulo }}</h1>
      <p v-if="nota || $slots.nota" class="nota"><slot name="nota">{{ nota }}</slot></p>
    </div>
    <div v-if="$slots.acciones" class="acciones"><slot name="acciones" /></div>
  </header>
</template>

<style scoped>
.encabezado-pantalla { display: flex; flex-wrap: wrap; align-items: flex-start; justify-content: space-between; gap: var(--esp-3) var(--esp-4); margin-bottom: var(--esp-5); }
.encabezado-pantalla > div:first-child { min-width: 0; flex: 1 1 16rem; }
.encabezado-pantalla .nota { margin: var(--esp-1) 0 0; }
.acciones { display: flex; flex-wrap: wrap; gap: var(--esp-2); }
</style>
