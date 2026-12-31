<script setup lang="ts">
/**
 * Lo que se ve cuando no hay nada que mostrar o algo no se pudo leer. El estado va con ícono y palabras, no sólo con color.
 * tono: neutro (no hay nada), bien (no hay nada pendiente), atencion o error (no se pudo).
 */
withDefaults(defineProps<{ titulo: string; texto?: string; icono?: string; tono?: 'neutro' | 'bien' | 'atencion' | 'error' }>(), { tono: 'neutro' })
</script>

<template>
  <div class="estado-vacio" :class="tono" :role="tono === 'error' ? 'alert' : 'status'">
    <i :class="icono ?? { neutro: 'pi pi-inbox', bien: 'pi pi-check-circle', atencion: 'pi pi-exclamation-triangle', error: 'pi pi-times-circle' }[tono]" aria-hidden="true" />
    <div>
      <strong>{{ titulo }}</strong>
      <p v-if="texto">{{ texto }}</p>
      <div v-if="$slots.default" class="accion"><slot /></div>
    </div>
  </div>
</template>

<style scoped>
.estado-vacio { display: flex; align-items: flex-start; gap: var(--esp-3); padding: var(--esp-4); border: 1px solid var(--borde-estado); border-radius: var(--radio); background: var(--fondo-estado); color: var(--texto-estado); }
.estado-vacio > i { font-size: 1.35rem; line-height: 1.5rem; }
p { margin: var(--esp-1) 0 0; }
.accion { margin-top: var(--esp-3); }
.neutro { --texto-estado: var(--estado-neutro); --fondo-estado: var(--estado-neutro-fondo); --borde-estado: var(--estado-neutro-borde); }
.bien { --texto-estado: var(--estado-bien); --fondo-estado: var(--estado-bien-fondo); --borde-estado: var(--estado-bien-borde); }
.atencion { --texto-estado: var(--estado-atencion); --fondo-estado: var(--estado-atencion-fondo); --borde-estado: var(--estado-atencion-borde); }
.error { --texto-estado: var(--estado-error); --fondo-estado: var(--estado-error-fondo); --borde-estado: var(--estado-error-borde); }
</style>
