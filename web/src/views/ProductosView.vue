<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import Button from 'primevue/button'
import Checkbox from 'primevue/checkbox'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import Paginator from 'primevue/paginator'
import { http, mensajeError } from '@/shared/api/httpClient'
import { cantidad, hace, type EstadoDux } from '@/dux'
import { sesion } from '@/sesion'
import { textoLocal, type DatosLocal } from '@/stock'

interface Articulo {
  id: string
  codigo: string
  nombre: string
  talle: string | null
  color: string | null
  codigosBarra: string[]
  stock: number | null
  enLocal: boolean
  local: DatosLocal | null
}

const buscar = ref('')
const conStock = ref(true)
const sinBarras = ref(false)
/** Los que tienen stock y no tienen código de barras: hay que completarlos en Dux. */
const sinBarrasConStock = ref<number | null>(null)
const articulos = ref<Articulo[]>([])
const total = ref(0)
const porPagina = ref(50)
const primero = ref(0)
const cargando = ref(true)
const error = ref('')
const estado = ref<EstadoDux | null>(null)
const campo = ref<{ $el: HTMLInputElement } | null>(null)

const sinConectar = computed(() => estado.value && !estado.value.configurada)
let pedido = 0
let espera: number | undefined
let sondeo: number | undefined

async function cargar(desde = 0) {
  window.clearTimeout(espera)
  // Si llega tarde la respuesta de una búsqueda anterior, se descarta.
  const mio = ++pedido
  try {
    const { data } = await http.get('/productos', {
      params: { buscar: buscar.value.trim() || undefined, conStock: conStock.value, sinBarras: sinBarras.value || undefined, pagina: desde / porPagina.value + 1 },
    })
    if (mio !== pedido) return
    articulos.value = data.articulos
    total.value = data.total
    sinBarrasConStock.value = data.sinBarrasConStock
    porPagina.value = data.porPagina
    primero.value = desde
    error.value = ''
  } catch (e) {
    if (mio === pedido) error.value = mensajeError(e)
  } finally {
    if (mio === pedido) cargando.value = false
  }
}

async function cargarEstado() {
  const antes = estado.value?.enCurso
  try {
    estado.value = (await http.get<EstadoDux>('/dux/estado')).data
  } catch { /* La lista muestra su propio error; el estado se vuelve a pedir. */ }
  if (antes && !estado.value?.enCurso) await cargar(primero.value)
  window.clearTimeout(sondeo)
  sondeo = window.setTimeout(cargarEstado, estado.value?.enCurso ? 3000 : 60000)
}

// Al escribir se espera un momento; la pistola termina con Enter y busca enseguida.
watch(buscar, () => {
  window.clearTimeout(espera)
  espera = window.setTimeout(() => cargar(), 350)
})
watch([conStock, sinBarras], () => cargar())

async function buscarYa() {
  await cargar()
  // Queda seleccionado: la próxima lectura reemplaza a ésta.
  await nextTick()
  campo.value?.$el.select()
}

onMounted(() => { void cargar(); void cargarEstado() })
onBeforeUnmount(() => { window.clearTimeout(espera); window.clearTimeout(sondeo) })
</script>

<template>
  <h1>Productos</h1>
  <p class="nota">
    <template v-if="!estado">&nbsp;</template>
    <template v-else-if="estado.enCurso">Actualizando desde Dux…</template>
    <template v-else-if="estado.ultimaExitosa">Stock de {{ estado.deposito }} según Dux, actualizado {{ hace(estado.ultimaExitosa) }}.</template>
    <template v-else>Todavía no se leyó nada de Dux.</template>
  </p>
  <Message v-if="sinConectar" severity="info">
    Falta conectar con Dux.
    <RouterLink v-if="sesion.esAdministrador()" to="/dux">Conectar ahora</RouterLink>
    <template v-else>Pedíselo a un administrador.</template>
  </Message>
  <Message v-else-if="estado?.ultima?.estado === 'Fallida'" severity="warn">La última actualización falló: {{ estado.ultima.error }}</Message>

  <form class="buscador" role="search" @submit.prevent="buscarYa">
    <div class="campo">
      <label for="p-buscar">Buscar o escanear</label>
      <InputText id="p-buscar" ref="campo" v-model="buscar" type="search" placeholder="Nombre o código de barras" autocomplete="off" autocapitalize="none" enterkeyhint="search" autofocus fluid />
    </div>
    <label class="tilde"><Checkbox v-model="conStock" binary /> Sólo con stock</label>
    <label class="tilde" data-prueba="sin-barras"><Checkbox v-model="sinBarras" binary /> Sin código de barras<template v-if="sinBarrasConStock !== null"> ({{ cantidad(sinBarrasConStock) }} con stock)</template></label>
  </form>
  <p v-if="sinBarras" class="nota">Completales el código de barras en Dux: así se encuentran con la pistola.</p>

  <Message v-if="error" severity="error">{{ error }}</Message>
  <p v-else-if="cargando" class="nota">Cargando…</p>
  <p v-else-if="!articulos.length" class="nota">
    {{ buscar.trim() ? `No hay productos que coincidan con «${buscar.trim()}».` : 'No hay productos para mostrar.' }}
    <Button v-if="conStock && estado?.articulos" label="Incluir los que no tienen stock" link @click="conStock = false" />
  </p>
  <template v-else>
    <p class="total">{{ cantidad(total) }} {{ total === 1 ? 'artículo' : 'artículos' }}</p>
    <ul>
      <li v-for="a in articulos" :key="a.id">
        <div>
          <strong>{{ a.nombre }}</strong>
          <span v-if="a.talle || a.color" class="variante">{{ [a.talle && `Talle ${a.talle}`, a.color].filter(Boolean).join(', ') }}</span>
          <RouterLink v-if="sesion.puede('stock.ver')" :to="{ path: '/stock', query: { articulo: a.id } }" class="donde">Dónde está</RouterLink>
          <small><template v-if="a.codigosBarra.length">Código de barras {{ a.codigosBarra.join(' / ') }}</template><template v-else>Sin código de barras</template></small>
        </div>
        <div class="stock" :class="{ cero: (a.stock ?? 0) <= 0 }">
          <b>{{ a.stock === null ? 'Sin dato' : cantidad(a.stock) }}</b>
          <small v-if="a.stock !== null">en stock</small>
          <small v-if="a.local" class="local" data-prueba="local">{{ textoLocal(a.local) }}</small>
        </div>
      </li>
    </ul>
    <Paginator v-if="total > porPagina" :first="primero" :rows="porPagina" :total-records="total" template="PrevPageLink CurrentPageReport NextPageLink" current-page-report-template="{first} a {last} de {totalRecords}" @page="cargar($event.first)" />
  </template>
</template>

<style scoped>
.buscador { display: flex; flex-wrap: wrap; align-items: end; gap: .5rem 1.25rem; margin: 1.25rem 0; }
.buscador .campo { flex: 1 1 18rem; }
.tilde { display: flex; align-items: center; gap: .6rem; min-height: 2.6rem; cursor: pointer; }
.total { margin: 0 0 .5rem; color: var(--suave); font-size: .93rem; }
ul { list-style: none; margin: 0; padding: 0; border-top: 1px solid var(--linea); }
li { display: flex; justify-content: space-between; align-items: center; gap: 1rem; padding: .75rem 0; border-bottom: 1px solid var(--linea); }
li > div:first-child { display: grid; overflow-wrap: anywhere; }
li small { color: var(--suave); }
.donde { order: 9; font-size: .9rem; color: var(--acento); }
.local { color: #7a5a12; }
.stock { display: grid; justify-items: end; white-space: nowrap; line-height: 1.2; font-variant-numeric: tabular-nums; }
.stock b { font-size: 1.25rem; }
.cero b { color: var(--suave); font-weight: 500; }
</style>
