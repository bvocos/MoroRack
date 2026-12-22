<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import Message from 'primevue/message'
import Tag from 'primevue/tag'
import { http } from '@/shared/api/httpClient'
import { sesion } from '@/sesion'
import { proximoModulo, type Modulo } from '@/modulos'

const modulos = ref<Modulo[]>([])
const baseConectada = ref(true)
const error = ref(false)
const cargando = ref(true)
const proximo = computed(() => proximoModulo(modulos.value))

onMounted(async () => {
  try {
    const [lista, estado] = await Promise.all([
      http.get<Modulo[]>('/sistema/modulos'),
      http.get<{ baseDeDatos: boolean }>('/sistema/estado'),
    ])
    modulos.value = lista.data
    baseConectada.value = estado.data.baseDeDatos
  } catch {
    error.value = true
  } finally {
    cargando.value = false
  }
})
</script>

<template>
  <h1>Hola, {{ sesion.estado.persona?.nombre }}</h1>
  <p v-if="cargando" class="nota">Cargando…</p>
  <Message v-else-if="error" severity="error">No se pudo conectar con la API. Probá de nuevo en unos segundos.</Message>
  <template v-else>
    <p v-if="proximo" class="nota">Estos son los módulos de MoroRack. El próximo es {{ proximo.nombre }}.</p>
    <Message v-if="!baseConectada" severity="warn">La API no llega a la base de datos. En tu máquina: docker compose up -d postgres</Message>
    <ol>
      <li v-for="m in modulos" :key="m.clave">
        <span class="fase">Fase {{ m.fase }}</span>
        <div><strong>{{ m.nombre }}</strong><p>{{ m.descripcion }}</p></div>
        <Tag :severity="m.estado === 'Disponible' ? 'success' : 'secondary'" :value="m.estado" />
      </li>
    </ol>
  </template>
</template>

<style scoped>
ol { list-style: none; margin: 1.25rem 0 0; padding: 0; border-top: 1px solid var(--linea); }
li { display: grid; grid-template-columns: 4.5rem 1fr auto; gap: 1rem; align-items: center; padding: .9rem 0; border-bottom: 1px solid var(--linea); }
li p { margin: 0; color: var(--suave); font-size: .93rem; }
.fase { color: var(--acento); font-weight: 600; font-size: .9rem; }
@media (max-width: 30rem) { li { grid-template-columns: 1fr auto; } .fase { grid-column: 1 / -1; } }
</style>
