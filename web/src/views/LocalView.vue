<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import SelectButton from 'primevue/selectbutton'
import { http, mensajeError } from '@/shared/api/httpClient'
import { barrasMasChico, textoLocal, variante, verCantidad, type ArticuloStock, type DatosLocal } from '@/stock'

/**
 * La sección «Local»: los productos marcados «en el local». LOCAL no es una ubicación del plano: lo que hay ahí se calcula con
 * Dux (lo que dice Dux, más lo pagado sin retirar, menos lo ubicado en el depósito). Se ve también si hay en el depósito y dónde.
 */
interface Fila {
  articulo: ArticuloStock
  local: DatosLocal | null
  ubicado: number
  ubicaciones: { plantaId:string; planta:string; codigo: string; cantidad: number }[]
  desde: string | null
}
interface Respuesta { total: number; filas: Fila[]; marcas: string[]; categorias: string[] }

const buscar = ref('')
const marca = ref('')
const categoria = ref('')
const deposito = ref<'todos' | 'con' | 'sin'>('todos')
const datos = ref<Respuesta | null>(null)
const cargando = ref(false)
const error = ref<string | null>(null)
const unidades = computed(() => (datos.value?.filas ?? []).reduce((s, f) => s + (f.local?.cantidad ?? 0), 0))

let pedido = 0
async function cargar() {
  const yo = ++pedido
  cargando.value = true
  try {
    const { data } = await http.get<Respuesta>('/stock/local', {
      params: { buscar: buscar.value.trim() || undefined, marca: marca.value || undefined, categoria: categoria.value || undefined, deposito: deposito.value === 'todos' ? undefined : deposito.value },
    })
    if (yo !== pedido) return
    datos.value = data
    error.value = null
  } catch (e) {
    if (yo === pedido) error.value = mensajeError(e)
  } finally {
    if (yo === pedido) cargando.value = false
  }
}

let tecleo = 0
watch(buscar, () => { window.clearTimeout(tecleo); tecleo = window.setTimeout(() => void cargar(), 300) })
watch([marca, categoria, deposito], () => void cargar())
onMounted(() => void cargar())

const fecha = (valor: string | null) => valor ? new Date(valor).toLocaleDateString('es-AR', { day: 'numeric', month: 'numeric', year: '2-digit' }) : 'sin registro'
</script>

<template>
  <h1>Local</h1>
  <RouterLink to="/deposito">Ver planta baja en el plano</RouterLink>
  <p class="nota">Los productos que están en el local. No son una ubicación del plano: la cantidad sale de Dux, menos lo que está ubicado en el depósito.
    <RouterLink to="/local/nunca-exhibidos" data-prueba="ir-nunca-exhibidos">Productos que nunca se exhibieron</RouterLink></p>

  <dl v-if="datos" class="resumen" data-prueba="resumen-local">
    <div><dt>Productos</dt><dd>{{ verCantidad(datos.total) }}</dd></div>
    <div><dt>Unidades, según Dux</dt><dd>{{ verCantidad(unidades) }}</dd></div>
  </dl>

  <div class="filtros">
    <InputText v-model="buscar" placeholder="Buscar por nombre o código de barras" autocomplete="off" aria-label="Buscar en el local" data-prueba="buscar-local" />
    <select v-model="marca" aria-label="Marca" data-prueba="marca-local">
      <option value="">Todas las marcas</option>
      <option v-for="m in datos?.marcas ?? []" :key="m" :value="m">{{ m }}</option>
    </select>
    <select v-model="categoria" aria-label="Categoría" data-prueba="categoria-local">
      <option value="">Todas las categorías</option>
      <option v-for="c in datos?.categorias ?? []" :key="c" :value="c">{{ c }}</option>
    </select>
    <SelectButton v-model="deposito" :options="[{ v: 'todos', t: 'Todos' }, { v: 'con', t: 'También en el depósito' }, { v: 'sin', t: 'Sólo en el local' }]"
      option-label="t" option-value="v" :allow-empty="false" aria-label="En el depósito" data-prueba="deposito-local" />
  </div>

  <Message v-if="error" severity="error">{{ error }}</Message>
  <p v-else-if="datos && !datos.filas.length" class="nota">No hay productos en el local con esos filtros.</p>
  <ul v-else-if="datos" class="filas" :class="{ cargando }">
    <li v-for="f in datos.filas" :key="f.articulo.id" data-prueba="fila-local" :data-codigo="f.articulo.codigo">
      <div class="producto">
        <RouterLink :to="{ path: '/stock', query: { articulo: f.articulo.id } }"><strong>{{ f.articulo.nombre }}</strong></RouterLink>
        <small>{{ [variante(f.articulo), barrasMasChico(f.articulo.codigosBarra), f.articulo.marcaLocal, f.articulo.categoriaLocal].filter(Boolean).join(' · ') }}</small>
        <small>En el local desde {{ fecha(f.desde) }}</small>
      </div>
      <div class="cantidad" data-prueba="cantidad-local">{{ textoLocal(f.local) }}</div>
      <div class="deposito" data-prueba="en-deposito">
        <template v-if="f.ubicaciones.length">
          También en el depósito: <b>{{ verCantidad(f.ubicado) }}</b>
          <small><RouterLink v-for="u in f.ubicaciones" :key="u.codigo" :to="{path:'/deposito',query:{plantaId:u.plantaId}}">{{u.planta}} · {{u.codigo}} ({{verCantidad(u.cantidad)}}) </RouterLink></small>
        </template>
        <small v-else>Nada en el depósito</small>
      </div>
    </li>
  </ul>
</template>

<style scoped>
.resumen { display: flex; flex-wrap: wrap; gap: 1rem 2.5rem; margin: 0 0 1rem; }
.resumen dt { color: var(--suave); font-size: .9rem; }
.resumen dd { margin: 0; font-size: 1.5rem; font-weight: 600; font-variant-numeric: tabular-nums; }
.filtros { display: flex; flex-wrap: wrap; gap: .75rem; align-items: center; margin-bottom: 1rem; }
.filtros .p-inputtext { flex: 1 1 16rem; }
.filtros select { font: inherit; padding: .5rem; border: 1px solid #cbd5e1; border-radius: 6px; max-width: 100%; }
.filtros :deep(.p-selectbutton) { flex-wrap: wrap; }
.filas { list-style: none; margin: 0; padding: 0; border-top: 1px solid var(--linea); }
.filas.cargando { opacity: .6; }
.filas li { display: grid; grid-template-columns: minmax(0, 2fr) minmax(0, 1fr) minmax(0, 1.5fr); gap: .4rem 1rem; align-items: start; padding: .6rem 0; border-bottom: 1px solid var(--linea); }
.producto, .deposito { display: grid; overflow-wrap: anywhere; }
small { color: var(--suave); }
.cantidad { font-weight: 600; }
@media (max-width: 40rem) {
  .filas li { grid-template-columns: minmax(0, 1fr); }
}
</style>
