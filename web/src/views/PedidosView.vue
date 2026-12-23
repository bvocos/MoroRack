<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Message from 'primevue/message'
import Tag from 'primevue/tag'
import { http, mensajeError } from '@/shared/api/httpClient'
import { sesion } from '@/sesion'
import { antiguedad, ESTADOS, marcas, type EstadoPedido, type ListaPedidos } from '@/pedidos'

const ruta = useRoute()
const router = useRouter()
const lista = ref<ListaPedidos | null>(null)
const error = ref('')
const ahora = ref(Date.now())
const estado = computed<EstadoPedido>(() => (ESTADOS.some(e => e.valor === ruta.query.estado) ? ruta.query.estado as EstadoPedido : 'PorPreparar'))
const pedidos = computed(() => lista.value?.pedidos.filter(p => p.estado === estado.value) ?? [])
let sondeo: number | undefined

async function cargar() {
  window.clearTimeout(sondeo)
  try {
    lista.value = (await http.get<ListaPedidos>('/pedidos')).data
    ahora.value = Date.now()
    error.value = ''
  } catch (e) {
    error.value = mensajeError(e)
  }
  // Los pedidos nuevos llegan solos: la lista se refresca cada medio minuto.
  sondeo = window.setTimeout(cargar, 30000)
}

onMounted(cargar)
onBeforeUnmount(() => window.clearTimeout(sondeo))
watch(estado, () => window.scrollTo({ top: 0 }))

const elegir = (e: EstadoPedido) => router.replace({ query: e === 'PorPreparar' ? {} : { estado: e } })
</script>

<template>
  <div class="encabezado">
    <div>
      <h1>Pedidos</h1>
      <p class="nota">Los pagados de Tienda Nube, del más viejo al más nuevo.</p>
    </div>
    <RouterLink v-if="sesion.puede('stock.ver')" to="/stock/comparacion" class="enlace">Comparar con Dux</RouterLink>
  </div>
  <nav class="estados" aria-label="Estados">
    <button v-for="e in ESTADOS" :key="e.valor" type="button" :class="{ elegido: e.valor === estado }" :aria-pressed="e.valor === estado" @click="elegir(e.valor)">
      {{ e.texto }} <span class="cuenta">{{ lista?.cuantos[e.valor] ?? '·' }}</span>
    </button>
  </nav>
  <Message v-if="error" severity="error">{{ error }}</Message>
  <p v-if="!lista && !error" class="nota">Cargando…</p>
  <p v-else-if="lista && !pedidos.length" class="nota vacio">No hay pedidos {{ ESTADOS.find(e => e.valor === estado)?.texto.toLowerCase() }}.</p>

  <ul v-if="pedidos.length" class="pedidos">
    <li v-for="p in pedidos" :key="p.id" :data-numero="p.numero">
      <RouterLink :to="`/pedidos/${p.id}`">
        <span class="numero">#{{ p.numero }}</span>
        <span class="dato ant"><small>Antigüedad</small>{{ antiguedad(p, ahora) }}</span>
        <span class="dato prod"><small>Productos</small>{{ p.productos }}</span>
        <span class="dato ent"><small>Entrega</small>{{ p.retiro ? 'Retira' : 'Envío' }}</span>
        <span class="comprador">{{ p.comprador ?? '' }}</span>
        <span class="marcas"><Tag v-for="m in marcas(p)" :key="m.texto" :severity="m.tipo" :value="m.texto" /></span>
      </RouterLink>
    </li>
  </ul>
</template>

<style scoped>
.enlace { color: var(--acento); }
.estados { display: flex; flex-wrap: wrap; gap: .4rem; margin: .5rem 0 1rem; }
.estados button { font: inherit; padding: .5rem .85rem; border: 1px solid var(--linea); background: #fff; border-radius: 999px; cursor: pointer; color: var(--tinta); }
.estados button.elegido { background: var(--tinta); color: #fff; border-color: var(--tinta); }
.cuenta { display: inline-block; min-width: 1.5rem; margin-left: .25rem; padding: 0 .35rem; border-radius: 999px; background: #eceae2; color: var(--tinta); font-size: .85rem; font-variant-numeric: tabular-nums; }
.elegido .cuenta { background: #33443e; color: #fff; }
.vacio { padding: 2rem 0; text-align: center; }
.pedidos { list-style: none; margin: 0; padding: 0; display: grid; gap: .5rem; }
.pedidos a { display: grid; grid-template-columns: 6rem 7rem 6rem 6rem 1fr; grid-template-areas: 'numero ant prod ent comprador' 'marcas marcas marcas marcas marcas'; align-items: center;
  gap: .25rem 1rem; padding: .75rem 1rem; background: #fff; border: 1px solid var(--linea); border-radius: 8px; color: inherit; text-decoration: none; }
.pedidos a:hover { border-color: var(--acento); }
.numero { grid-area: numero; font-size: 1.25rem; font-weight: 700; font-variant-numeric: tabular-nums; }
.dato { display: grid; line-height: 1.25; font-variant-numeric: tabular-nums; }
.ant { grid-area: ant; } .prod { grid-area: prod; } .ent { grid-area: ent; }
.dato small { color: var(--suave); font-size: .75rem; }
.comprador { grid-area: comprador; color: var(--suave); text-align: right; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.marcas { grid-area: marcas; display: flex; flex-wrap: wrap; gap: .35rem; }
.marcas:empty { display: none; }
@media (max-width: 40rem) {
  .pedidos a { grid-template-columns: 1fr 1fr 1fr; grid-template-areas: 'numero numero comprador' 'ant prod ent' 'marcas marcas marcas'; }
}
</style>
