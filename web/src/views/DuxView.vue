<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, reactive, ref } from 'vue'
import Button from 'primevue/button'
import InputNumber from 'primevue/inputnumber'
import Message from 'primevue/message'
import Password from 'primevue/password'
import Select from 'primevue/select'
import ToggleSwitch from 'primevue/toggleswitch'
import { useToast } from 'primevue/usetoast'
import { http, mensajeError } from '@/shared/api/httpClient'
import { cantidad, resumen, type EstadoDux, type Sincronizacion } from '@/dux'
import AjustesDux from './AjustesDux.vue'

interface Conexion {
  token: string | null
  idDeposito: number | null
  deposito: string | null
  activa: boolean
  frecuenciaMinutos: number
  historial: Sincronizacion[]
}

const toast = useToast()
const conexion = ref<Conexion | null>(null)
const estado = ref<EstadoDux | null>(null)
const depositos = ref<{ id: number; nombre: string }[]>([])
const f = reactive({ idDeposito: null as number | null, activa: true, frecuenciaMinutos: 10 })
const token = ref('')
const cambiandoToken = ref(false)
const ocupado = ref('')
const error = ref('')
const errorToken = ref('')
const ultima = computed(() => estado.value?.ultima ?? null)
const fecha = new Intl.DateTimeFormat('es-AR', { dateStyle: 'short', timeStyle: 'short', timeZone: 'America/Argentina/Buenos_Aires' })
let sondeo: number | undefined

async function actualizar() {
  const [c, e] = await Promise.all([http.get<Conexion>('/dux'), http.get<EstadoDux>('/dux/estado')])
  conexion.value = c.data
  estado.value = e.data
  window.clearTimeout(sondeo)
  if (e.data.enCurso) sondeo = window.setTimeout(() => actualizar().catch(() => {}), 3000)
}

async function cargarDepositos() {
  depositos.value = (await http.get('/dux/depositos')).data
  if (f.idDeposito === null && depositos.value.length === 1) f.idDeposito = depositos.value[0]!.id
}

/** Corre una acción con su botón ocupado y muestra el error, si hay. */
async function hacer(nombre: string, accion: () => Promise<void>, mostrar = error) {
  ocupado.value = nombre
  mostrar.value = ''
  try { await accion() } catch (e) { mostrar.value = mensajeError(e) } finally { ocupado.value = '' }
}

onMounted(() => hacer('cargar', async () => {
  await actualizar()
  const c = conexion.value!
  Object.assign(f, { idDeposito: c.idDeposito, activa: c.activa, frecuenciaMinutos: c.frecuenciaMinutos })
  if (c.token) await cargarDepositos()
}))
onBeforeUnmount(() => window.clearTimeout(sondeo))

const guardarToken = () => hacer('token', async () => {
  await http.put('/dux/token', { token: token.value }, { timeout: 90000 })
  token.value = ''
  cambiandoToken.value = false
  toast.add({ severity: 'success', summary: 'Dux aceptó el token', life: 3000 })
  await actualizar()
  await cargarDepositos()
}, errorToken)

const guardar = () => hacer('guardar', async () => {
  await http.put('/dux', f, { timeout: 90000 })
  toast.add({ severity: 'success', summary: 'Configuración guardada', life: 3000 })
  await actualizar()
})

const sincronizar = (aceptarFaltantes: boolean) => hacer('sincronizar', async () => {
  await http.post('/dux/sincronizar', { aceptarFaltantes })
  await actualizar()
})
</script>

<template>
  <h1>Conexión con Dux</h1>
  <p class="nota">MoroRack lee de Dux los productos y su stock. Lo único que escribe son los ajustes de stock que aprueba un Administrador.</p>
  <Message v-if="error" severity="error">{{ error }}</Message>
  <p v-if="!conexion && !error" class="nota">Cargando…</p>

  <template v-if="conexion">
    <section>
      <h2>1. Token</h2>
      <p v-if="conexion.token && !cambiandoToken" class="linea">
        Cargado, termina en <strong>{{ conexion.token }}</strong>.
        <Button label="Cambiarlo" link @click="cambiandoToken = true" />
      </p>
      <form v-else class="formulario" @submit.prevent="guardarToken">
        <div class="campo">
          <label for="d-token">Token de la API de Dux</label>
          <Password v-model="token" input-id="d-token" :feedback="false" toggle-mask fluid :input-props="{ autocomplete: 'off', required: true }" />
          <small>Se genera en Dux, en la configuración de la API. Se guarda cifrado y no se vuelve a mostrar.</small>
        </div>
        <Message v-if="errorToken" severity="error">{{ errorToken }}</Message>
        <div class="acciones">
          <Button type="submit" label="Probar y guardar" :loading="ocupado === 'token'" />
          <Button v-if="conexion.token" label="Cancelar" severity="secondary" text @click="cambiandoToken = false" />
        </div>
      </form>
    </section>

    <section v-if="conexion.token">
      <h2>2. Depósito</h2>
      <form class="formulario" @submit.prevent="guardar">
        <div class="campo">
          <label for="d-deposito">Depósito de Dux</label>
          <Select v-model="f.idDeposito" label-id="d-deposito" :options="depositos" option-label="nombre" option-value="id" placeholder="Elegí el depósito" fluid />
        </div>
        <label class="tilde"><ToggleSwitch v-model="f.activa" /> Actualizar solo</label>
        <div v-if="f.activa" class="campo">
          <label for="d-frecuencia">Cada cuántos minutos</label>
          <InputNumber v-model="f.frecuenciaMinutos" input-id="d-frecuencia" :min="5" :max="1440" show-buttons />
        </div>
        <div class="acciones"><Button type="submit" label="Guardar" :loading="ocupado === 'guardar'" /></div>
      </form>
    </section>

    <section v-if="estado?.configurada">
      <h2>3. Productos</h2>
      <dl>
        <div><dt>Artículos</dt><dd>{{ cantidad(estado.articulos) }}</dd></div>
        <div><dt>Con stock</dt><dd>{{ cantidad(estado.conStock) }}</dd></div>
        <div><dt>Con stock y sin código de barras</dt><dd>{{ cantidad(estado.conStockSinCodigoBarra) }}</dd></div>
      </dl>
      <Message v-if="ultima?.estado === 'Fallida' && !estado.enCurso" severity="warn">
        {{ ultima.error }}
        <Button v-if="ultima.pideConfirmacion" label="Está bien, aplicar igual" link @click="sincronizar(true)" />
      </Message>
      <div class="acciones">
        <Button :label="estado.enCurso ? 'Leyendo Dux…' : 'Actualizar ahora'" severity="secondary" :loading="estado.enCurso || ocupado === 'sincronizar'" @click="sincronizar(false)" />
        <RouterLink to="/productos">Ver productos</RouterLink>
      </div>
      <h3 v-if="conexion.historial.length">Últimas actualizaciones</h3>
      <ol>
        <li v-for="s in conexion.historial" :key="s.id">
          <time :datetime="s.inicio">{{ fecha.format(new Date(s.inicio)) }}</time>
          <span>{{ resumen(s) }} <small>{{ s.origen }}</small></span>
        </li>
      </ol>
    </section>
    <AjustesDux v-if="estado?.configurada" />
  </template>
</template>

<style scoped>
section { padding: 1.25rem 0 1.5rem; border-top: 1px solid var(--linea); }
.formulario, .linea { max-width: 28rem; }
h2 { font-size: 1.15rem; margin: 0 0 .75rem; }
h3 { font-size: 1rem; margin: 1.5rem 0 .25rem; }
.linea { margin: 0; }
.tilde { display: flex; align-items: center; gap: .6rem; cursor: pointer; }
.acciones { display: flex; flex-wrap: wrap; align-items: center; gap: .5rem 1.25rem; }
.acciones a { color: var(--acento); }
dl { display: flex; flex-wrap: wrap; gap: 1rem 2.5rem; margin: 0 0 1.25rem; }
dt { color: var(--suave); font-size: .93rem; }
dd { margin: 0; font-size: 1.5rem; font-weight: 600; font-variant-numeric: tabular-nums; }
ol { list-style: none; margin: 0; padding: 0; }
li { display: grid; grid-template-columns: 9.5rem 1fr; gap: .1rem 1rem; padding: .5rem 0; font-size: .93rem; }
time, li small { color: var(--suave); }
@media (max-width: 40rem) { li { grid-template-columns: 1fr; } }
</style>
