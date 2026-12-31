<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import Message from 'primevue/message'
import Tag from 'primevue/tag'
import EncabezadoPantalla from '@/shared/ui/EncabezadoPantalla.vue'
import EstadoVacio from '@/shared/ui/EstadoVacio.vue'
import Tarjeta from '@/shared/ui/Tarjeta.vue'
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
  <EncabezadoPantalla :titulo="'Hola, ' + (sesion.estado.persona?.nombre ?? '')"
    :nota="cargando ? 'Cargando…' : !error && proximo ? 'Estos son los módulos de MoroRack. El próximo es ' + proximo.nombre + '.' : undefined" />
  <EstadoVacio v-if="!cargando && error" tono="error" titulo="No se pudo conectar con la API." texto="Probá de nuevo en unos segundos." />
  <Tarjeta v-else-if="!cargando">
    <Message v-if="!baseConectada" severity="warn">La API no llega a la base de datos. En tu máquina: docker compose up -d postgres</Message>
    <ol>
      <li v-for="m in modulos" :key="m.clave">
        <span class="fase">Fase {{ m.fase }}</span>
        <div><strong>{{ m.nombre }}</strong><p>{{ m.descripcion }}</p></div>
        <Tag :severity="m.estado === 'Disponible' ? 'success' : 'secondary'" :value="m.estado" />
      </li>
    </ol>
  </Tarjeta>
</template>

<style scoped>
ol { list-style: none; margin: 0; padding: 0; }
li:last-child { border-bottom: 0; }
li { display: grid; grid-template-columns: 4.5rem 1fr auto; gap: 1rem; align-items: center; padding: .9rem 0; border-bottom: 1px solid var(--linea); }
li p { margin: 0; color: var(--suave); font-size: .93rem; }
.fase { color: var(--acento); font-weight: 600; font-size: .9rem; }
@media (max-width: 30rem) { li { grid-template-columns: 1fr auto; } .fase { grid-column: 1 / -1; } }
</style>
