<script setup lang="ts">
// Ajustes de stock en Dux (sólo el Administrador): el modo (Simulación, Prueba, Activo), con qué sucursal y personal se
// cargan, y los pendientes para aprobar o descartar. Antes de mandar, la API relee Dux; ante una respuesta dudosa busca el
// código del ajuste antes de reintentar.
import { computed, onMounted, ref } from 'vue'
import { RouterLink } from 'vue-router'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import Select from 'primevue/select'
import Tag from 'primevue/tag'
import { http, mensajeError } from '@/shared/api/httpClient'
import { verCantidad } from '@/stock'
import FotoProducto from './FotoProducto.vue'
import { cuentaDiferencia, ESTADOS_AJUSTE, MODOS, type AjusteDux, type ModoAjustes } from '@/ajustes'

interface Configuracion { modo: ModoAjustes; idSucursal: number | null; sucursal: string | null; idPersonal: number | null; personal: string | null; deposito: string | null }
interface Opcion { id: number; nombre: string }

const config = ref<Configuracion | null>(null)
const ajustes = ref<AjusteDux[]>([])
const pedidosSinEmparejar = ref(0)
const tiendaNubeRevisadaEn = ref<string | null>(null)
const sucursales = ref<Opcion[]>([])
const personales = ref<Opcion[]>([])
const elegidos = ref<string[]>([])
const error = ref('')
const aviso = ref<{ tipo: 'success' | 'warn' | 'error' | 'info'; texto: string } | null>(null)
const ocupado = ref(false)
const cambioModo = ref<ModoAjustes | null>(null)
const descartando = ref(false)
const motivo = ref('')
const verTodos = ref(false)

const pendientes = computed(() => ajustes.value.filter(a => a.estado === 'Pendiente' || a.estado === 'Rechazado'))
const sinConfirmar = computed(() => ajustes.value.filter(a => a.estado === 'SinConfirmar' || (a.estado === 'Enviando' && a.trabado)))

async function cargar() {
  try {
    const [c, l] = await Promise.all([
      http.get<Configuracion>('/dux/ajustes/configuracion'),
      http.get<{ ajustes: AjusteDux[]; pedidosSinEmparejar: number; tiendaNubeRevisadaEn: string | null }>('/dux/ajustes', { params: verTodos.value ? { estado: 'todos' } : {} }),
    ])
    config.value = c.data
    ajustes.value = l.data.ajustes
    pedidosSinEmparejar.value = l.data.pedidosSinEmparejar
    tiendaNubeRevisadaEn.value = l.data.tiendaNubeRevisadaEn
    elegidos.value = elegidos.value.filter(id => ajustes.value.some(a => a.id === id))
    error.value = ''
  } catch (e) { error.value = mensajeError(e) }
}

async function cargarOpciones() {
  try {
    const { data } = await http.get<{ sucursales: Opcion[]; personales: Opcion[] }>('/dux/ajustes/opciones')
    sucursales.value = data.sucursales
    personales.value = data.personales
  } catch (e) { aviso.value = { tipo: 'warn', texto: `No se pudieron leer sucursales y personal de Dux: ${mensajeError(e)}` } }
}

onMounted(async () => { await cargar(); void cargarOpciones() })

async function guardarDestino(campo: 'sucursal' | 'personal', id: number) {
  const lista = campo === 'sucursal' ? sucursales.value : personales.value
  const nombre = lista.find(o => o.id === id)?.nombre ?? null
  try {
    const { data } = await http.put<Configuracion>('/dux/ajustes/configuracion',
      campo === 'sucursal' ? { idSucursal: id, sucursal: nombre } : { idPersonal: id, personal: nombre })
    config.value = data
  } catch (e) { aviso.value = { tipo: 'error', texto: mensajeError(e) } }
}

async function confirmarModo() {
  const modo = cambioModo.value
  if (!modo) return
  try {
    const { data } = await http.put<Configuracion>('/dux/ajustes/configuracion', { modo, confirmar: true })
    config.value = data
    aviso.value = { tipo: 'success', texto: `Ajustes en Dux: modo ${MODOS[modo].nombre}.` }
  } catch (e) { aviso.value = { tipo: 'error', texto: mensajeError(e) } }
  cambioModo.value = null
}

function alternar(id: string) {
  elegidos.value = elegidos.value.includes(id) ? elegidos.value.filter(x => x !== id) : [...elegidos.value, id]
}

async function accion(ruta: 'aprobar' | 'reintentar', ids: string[]) {
  if (!ids.length || ocupado.value) return
  ocupado.value = true
  try {
    // Releer Dux y mandar puede tardar: aunque el navegador corte, la aprobación sigue en el servidor.
    const { data } = await http.post<{ resultados: { id: string; estado: string; mensaje: string }[] }>(`/dux/ajustes/${ruta}`, { ids }, { timeout: 240000 })
    const malos = data.resultados.filter(r => !['Verificado', 'Simulado'].includes(r.estado))
    aviso.value = malos.length
      ? { tipo: 'warn', texto: data.resultados.map(r => r.mensaje).join(' ') }
      : { tipo: 'success', texto: data.resultados.map(r => r.mensaje).join(' ') }
    elegidos.value = []
  } catch (e) { aviso.value = { tipo: 'error', texto: mensajeError(e) } }
  finally { ocupado.value = false; await cargar() }
}

async function descartar() {
  if (!motivo.value.trim()) return
  try {
    await http.post('/dux/ajustes/descartar', { ids: elegidos.value, motivo: motivo.value.trim() })
    aviso.value = { tipo: 'info', texto: 'Descartados.' }
    elegidos.value = []
  } catch (e) { aviso.value = { tipo: 'error', texto: mensajeError(e) } }
  descartando.value = false
  motivo.value = ''
  await cargar()
}

const signo = (n: number) => (n > 0 ? '+' : '') + verCantidad(n)
const fecha = new Intl.DateTimeFormat('es-AR', { dateStyle: 'short', timeStyle: 'short', timeZone: 'America/Argentina/Buenos_Aires' })
</script>

<template>
  <section class="ajustes" data-prueba="ajustes-dux">
    <h2>4. Ajustes de stock en Dux</h2>
    <Message v-if="error" severity="error">{{ error }}</Message>
    <template v-if="config">
      <p class="nota">Lo que se cuenta con «Contar todo» y no coincide con Dux queda acá. Se manda la diferencia como ingreso o egreso, nunca el total, y antes se vuelve a leer Dux.</p>
      <div class="modos" role="radiogroup" aria-label="Modo de los ajustes">
        <button v-for="(m, clave) in MODOS" :key="clave" type="button" role="radio" :aria-checked="config.modo === clave" class="modo"
          :class="{ actual: config.modo === clave }" :data-modo="clave" @click="config.modo !== clave && (cambioModo = clave)">
          <strong>{{ m.nombre }}</strong><small>{{ m.descripcion }}</small>
        </button>
      </div>
      <div class="destino">
        <div class="campo">
          <label for="aj-sucursal">Sucursal de Dux</label>
          <Select :model-value="config.idSucursal" label-id="aj-sucursal" :options="sucursales" option-label="nombre" option-value="id"
            :placeholder="config.sucursal ?? 'Elegí la sucursal'" @update:model-value="(v: number) => guardarDestino('sucursal', v)" />
        </div>
        <div class="campo">
          <label for="aj-personal">Personal que figura en Dux</label>
          <Select :model-value="config.idPersonal" label-id="aj-personal" :options="personales" option-label="nombre" option-value="id"
            :placeholder="config.personal ?? 'Elegí quién'" @update:model-value="(v: number) => guardarDestino('personal', v)" />
        </div>
        <div class="campo"><span class="etiqueta">Depósito</span><b>{{ config.deposito ?? 'sin elegir' }}</b></div>
      </div>

      <Message v-if="pedidosSinEmparejar" severity="warn" data-prueba="pedidos-sin-emparejar">
        {{ pedidosSinEmparejar === 1 ? 'Hay 1 pedido abierto' : `Hay ${pedidosSinEmparejar} pedidos abiertos` }} con productos sin emparejar: no entran en lo pagado sin retirar.
        <RouterLink to="/tienda-nube">Resolverlos</RouterLink> antes de aprobar.
      </Message>
      <p class="nota" data-prueba="revision-tienda-nube">Tienda Nube revisada bien por última vez: {{ tiendaNubeRevisadaEn ? fecha.format(new Date(tiendaNubeRevisadaEn)) : 'nunca' }}. Un ajuste se aprueba sólo si Tienda Nube se revisó después del conteo.</p>

      <Message v-if="aviso" :severity="aviso.tipo" role="status" data-prueba="aviso-ajustes">{{ aviso.texto }}</Message>

      <div class="acciones">
        <Button :label="`Aprobar (${elegidos.length})`" icon="pi pi-check" :disabled="!elegidos.length || ocupado" :loading="ocupado" data-prueba="aprobar" @click="accion('aprobar', elegidos)" />
        <Button :label="`Descartar (${elegidos.length})`" severity="secondary" outlined :disabled="!elegidos.length || ocupado" data-prueba="descartar" @click="descartando = true" />
        <Button v-if="sinConfirmar.length" :label="`Buscar en Dux y reintentar (${sinConfirmar.length})`" icon="pi pi-refresh" severity="warn" outlined :disabled="ocupado"
          @click="accion('reintentar', sinConfirmar.map(a => a.id))" />
        <label class="tilde"><input v-model="verTodos" type="checkbox" @change="cargar"> Ver también los terminados</label>
      </div>

      <p v-if="!ajustes.length" class="nota" data-prueba="sin-ajustes">No hay ajustes{{ verTodos ? '' : ' pendientes' }}.</p>
      <table v-else class="tabla" data-prueba="lista-ajustes">
        <thead><tr><th></th><th></th><th>Producto</th><th>Dux</th><th>Contado</th><th>Diferencia</th><th>Estado</th></tr></thead>
        <tbody>
          <tr v-for="a in ajustes" :key="a.id" :class="{ grande: a.grande }" :data-id="a.id" data-prueba="ajuste">
            <td><input type="checkbox" :checked="elegidos.includes(a.id)" :disabled="!pendientes.includes(a)" :aria-label="`Elegir ${a.nombre}`" @change="alternar(a.id)"></td>
            <td><FotoProducto :articulo-id="a.articuloId" :nombre="a.nombre" chica /></td>
            <td>
              <strong>{{ a.nombre }}</strong>
              <small>Contó {{ a.contadoPor }} · {{ fecha.format(new Date(a.contadoEn)) }}<template v-if="a.vencido"> · tiene más de 24 horas</template></small>
              <small v-if="a.aviso" class="aviso-fila" data-prueba="aviso-ventas">{{ a.aviso }}</small>
              <small v-if="a.motivo" class="motivo">{{ a.motivo }}</small>
            </td>
            <td>{{ a.dux === null ? 's/d' : verCantidad(a.dux) }}<small v-if="a.pendiente"> + {{ verCantidad(a.pendiente) }}</small></td>
            <td>{{ verCantidad(a.contado) }}<small v-if="a.local !== null"> ({{ verCantidad(a.local) }} en el local)</small><small v-if="a.vendidasSinSalir" data-prueba="vendidas"> − {{ verCantidad(a.vendidasSinSalir) }} vendidas sin salir</small></td>
            <td class="diferencia" data-prueba="diferencia" :title="cuentaDiferencia(a)"><b>{{ signo(a.diferencia) }}</b><Tag v-if="a.grande" severity="danger" value="Grande" /><small class="cuenta">{{ cuentaDiferencia(a) }}</small></td>
            <td><Tag :severity="ESTADOS_AJUSTE[a.estado]?.tipo ?? 'secondary'" :value="ESTADOS_AJUSTE[a.estado]?.texto ?? a.estado" data-prueba="estado" /></td>
          </tr>
        </tbody>
      </table>
    </template>
  </section>

  <Dialog :visible="!!cambioModo" modal header="Cambiar el modo de los ajustes" :style="{ width: '28rem', maxWidth: '94vw' }" @update:visible="cambioModo = null">
    <p v-if="cambioModo">Pasar a <b>{{ MODOS[cambioModo].nombre }}</b>: {{ MODOS[cambioModo].descripcion }}</p>
    <p v-if="cambioModo && cambioModo !== 'Simulacion'"><b>Desde ahora, aprobar un ajuste lo carga en Dux.</b> Queda en la auditoría.</p>
    <template #footer>
      <Button label="Cancelar" severity="secondary" text @click="cambioModo = null" />
      <Button :label="`Pasar a ${cambioModo ? MODOS[cambioModo].nombre : ''}`" data-prueba="confirmar-modo" @click="confirmarModo" />
    </template>
  </Dialog>

  <Dialog v-model:visible="descartando" modal header="Descartar ajustes" :style="{ width: '26rem', maxWidth: '94vw' }">
    <label for="aj-motivo">Por qué se descartan</label>
    <InputText id="aj-motivo" v-model="motivo" fluid maxlength="250" />
    <template #footer>
      <Button label="Cancelar" severity="secondary" text @click="descartando = false" />
      <Button label="Descartar" :disabled="!motivo.trim()" data-prueba="confirmar-descarte" @click="descartar" />
    </template>
  </Dialog>
</template>

<style scoped>
.aviso-fila { display: block; color: var(--p-orange-700, #b45309); }
.cuenta { display: block; color: var(--p-text-muted-color); font-size: var(--letra-min); }
.ajustes { padding: 1.25rem 0 1.5rem; border-top: 1px solid var(--linea); }
h2 { font-size: 1.15rem; margin: 0 0 .75rem; }
.nota { color: var(--suave); }
.modos { display: flex; flex-wrap: wrap; gap: .5rem; margin: .75rem 0; }
.modo { display: grid; gap: .15rem; text-align: left; padding: .6rem .8rem; border: 1px solid var(--linea); border-radius: 8px; background: none; cursor: pointer; max-width: 16rem; }
.modo small { color: var(--suave); }
.modo.actual { border-color: var(--acento); box-shadow: inset 0 0 0 1px var(--acento); }
.destino { display: flex; flex-wrap: wrap; gap: .75rem 1.5rem; align-items: end; margin-bottom: .75rem; }
.campo { display: grid; gap: .25rem; }
.etiqueta { color: var(--suave); font-size: .9rem; }
.acciones { display: flex; flex-wrap: wrap; align-items: center; gap: .5rem 1rem; margin: .75rem 0; }
.tilde { display: flex; align-items: center; gap: .4rem; }
.tabla { width: 100%; border-collapse: collapse; }
.tabla th, .tabla td { text-align: left; padding: .4rem; border-bottom: 1px solid var(--linea); vertical-align: middle; }
.tabla td small { display: block; color: var(--suave); }
.tabla td .motivo { color: inherit; }
.tabla tr.grande .diferencia b { color: var(--p-red-600, #c62828); }
.diferencia { display: flex; gap: .4rem; align-items: center; }
@media (max-width: 40rem) { .tabla th:nth-child(4), .tabla td:nth-child(4) { display: none; } }
</style>
