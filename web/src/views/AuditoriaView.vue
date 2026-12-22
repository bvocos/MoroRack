<script setup lang="ts">
import { onMounted, reactive, ref } from 'vue'
import Button from 'primevue/button'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import Paginator from 'primevue/paginator'
import { http, mensajeError } from '@/shared/api/httpClient'
import { lineas, nombreEntidad, type Registro } from '@/auditoria'

const filtro = reactive({ buscar: '', desde: '', hasta: '' })
const registros = ref<Registro[]>([])
const total = ref(0)
const porPagina = ref(30)
const primero = ref(0)
const cargando = ref(true)
const error = ref('')
const fecha = new Intl.DateTimeFormat('es-AR', { dateStyle: 'short', timeStyle: 'short', timeZone: 'America/Argentina/Buenos_Aires' })

async function cargar(desde = 0) {
  primero.value = desde
  error.value = ''
  try {
    const { data } = await http.get('/auditoria', {
      params: { buscar: filtro.buscar || undefined, desde: filtro.desde || undefined, hasta: filtro.hasta || undefined, pagina: desde / porPagina.value + 1 },
    })
    registros.value = data.registros
    total.value = data.total
    porPagina.value = data.porPagina
  } catch (e) {
    error.value = mensajeError(e)
  } finally {
    cargando.value = false
  }
}
onMounted(() => cargar())
</script>

<template>
  <h1>Auditoría</h1>
  <p class="nota">Quién cambió qué y cuándo.</p>
  <form class="filtros" @submit.prevent="cargar()">
    <div class="campo"><label for="a-buscar">Buscar</label><InputText id="a-buscar" v-model="filtro.buscar" placeholder="Persona o dato" fluid /></div>
    <div class="campo"><label for="a-desde">Desde</label><InputText id="a-desde" v-model="filtro.desde" type="date" fluid /></div>
    <div class="campo"><label for="a-hasta">Hasta</label><InputText id="a-hasta" v-model="filtro.hasta" type="date" fluid /></div>
    <Button type="submit" label="Filtrar" severity="secondary" />
  </form>
  <Message v-if="error" severity="error">{{ error }}</Message>
  <p v-else-if="cargando" class="nota">Cargando…</p>
  <p v-else-if="!registros.length" class="nota">No hay cambios para mostrar.</p>
  <template v-else>
    <ol>
      <li v-for="r in registros" :key="r.id">
        <time :datetime="r.fechaHora">{{ fecha.format(new Date(r.fechaHora)) }}</time>
        <div>
          <strong>{{ r.usuario }}</strong>: {{ r.accion.toLowerCase() }} de {{ nombreEntidad(r.entidad) }}<template v-if="r.descripcion">, {{ r.descripcion }}</template>
          <p v-for="l in lineas(r)" :key="l">{{ l }}</p>
        </div>
      </li>
    </ol>
    <Paginator v-if="total > porPagina" :first="primero" :rows="porPagina" :total-records="total" template="PrevPageLink CurrentPageReport NextPageLink" current-page-report-template="{first} a {last} de {totalRecords}" @page="cargar($event.first)" />
  </template>
</template>

<style scoped>
.filtros { display: grid; grid-template-columns: 1fr 11rem 11rem auto; gap: .75rem; align-items: end; margin-bottom: 1.5rem; }
ol { list-style: none; margin: 0; padding: 0; border-top: 1px solid var(--linea); }
li { display: grid; grid-template-columns: 9.5rem 1fr; gap: .25rem 1rem; padding: .8rem 0; border-bottom: 1px solid var(--linea); overflow-wrap: anywhere; }
time, li p { color: var(--suave); font-size: .93rem; }
li p { margin: 0; }
@media (max-width: 40rem) {
  .filtros { grid-template-columns: 1fr 1fr; }
  .filtros > :first-child, .filtros > button { grid-column: 1 / -1; }
  li { grid-template-columns: 1fr; }
}
</style>
