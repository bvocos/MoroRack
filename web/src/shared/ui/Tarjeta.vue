<script setup lang="ts">
/** Un bloque de la pantalla, con su título opcional y sus acciones. */
defineProps<{ titulo?: string; etiqueta?: 'section' | 'div' }>()
</script>

<template>
  <component :is="etiqueta ?? 'section'" class="tarjeta">
    <header v-if="titulo || $slots.acciones" class="tarjeta-cabeza">
      <h2 v-if="titulo">{{ titulo }}</h2>
      <div v-if="$slots.acciones" class="tarjeta-acciones"><slot name="acciones" /></div>
    </header>
    <slot />
  </component>
</template>

<style scoped>
.tarjeta { background: var(--color-superficie); border: var(--borde); border-radius: var(--radio-grande); padding: var(--esp-4) var(--esp-5); box-shadow: var(--sombra); }
.tarjeta + .tarjeta { margin-top: var(--esp-4); }
.tarjeta-cabeza { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: var(--esp-2); margin-bottom: var(--esp-3); }
h2 { margin: 0; font-size: var(--letra-media); }
.tarjeta-acciones { display: flex; flex-wrap: wrap; gap: var(--esp-2); }
@media (max-width: 40rem) { .tarjeta { padding: var(--esp-4); } }
</style>
