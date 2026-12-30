<script setup lang="ts">
// «Contar todo» un producto: lo que espera Dux, lo ubicado, y lo que hay de verdad en cada ubicación (y en el local si está
// marcado Local), menos lo ya vendido que todavía no salió. Dux se lee en vivo al abrir y otra vez al confirmar: si cambió,
// se avisa y hay que revisar lo contado. Sólo se registra completo. Los estantes que no coinciden se corrigen con un movimiento «Ajuste»; la
// diferencia con Dux queda como ajuste pendiente para que la apruebe un Administrador.
import { computed, ref, watch } from 'vue'
import { usarTrabajoPendiente } from '@/version'
import { AxiosError } from 'axios'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import { http, mensajeError } from '@/shared/api/httpClient'
import { leerCantidad, nombreCompleto, verCantidad, type ArticuloStock } from '@/stock'
import FotoProducto from './FotoProducto.vue'

const props = defineProps<{ articuloId: string | null }>()
const emit = defineEmits<{ cerrar: [contado: boolean] }>()

interface Vista {
  articulo: ArticuloStock
  revision: number
  stockDux: number | null
  sinDux: string | null
  pendiente: number
  esperado: number | null
  ubicado: number
  enLocal: boolean
  ubicaciones: { id: string; codigo: string; cantidad: number }[]
}
interface Resultado {
  diferencia: number | null
  stockDux: number | null
  pendiente: number
  contadoDeposito: number
  contadoLocal: number | null
  vendidasSinSalir: number
  ajustados: { codigo: string; antes: number; ahora: number }[]
  ajuste: { id: string; diferencia: number; estado: string } | null
  sinDux: string | null
}

const vista = ref<Vista | null>(null)
const filas = ref<{ id: string; codigo: string; esperado: number; texto: string }[]>([])
const local = ref('')
const vendidas = ref('0')
const cambioDux = ref('')
const completo = ref(false)
const otra = ref('')
const error = ref('')
const enviando = ref(false)
const resultado = ref<Resultado | null>(null)
let idLectura = crypto.randomUUID()
/** Un conteo a medio cargar no se pierde por recargar sola ante una versión nueva. */
usarTrabajoPendiente(() => vista.value && !resultado.value && (enviando.value || local.value.trim() !== '' || filas.value.some(f => f.texto.trim() !== ''))
  ? 'el conteo a medio cargar' : null)

watch(() => props.articuloId, async id => {
  vista.value = null
  resultado.value = null
  error.value = ''
  completo.value = false
  local.value = ''
  vendidas.value = '0'
  cambioDux.value = ''
  otra.value = ''
  idLectura = crypto.randomUUID()
  if (!id) return
  try {
    const { data } = await http.get<Vista>(`/stock/contar-todo/${id}`)
    vista.value = data
    filas.value = data.ubicaciones.map(u => ({ id: u.id, codigo: u.codigo, esperado: u.cantidad, texto: '' }))
  } catch (e) { error.value = mensajeError(e) }
}, { immediate: true })

/** Al contar, 0 es una cantidad válida (no hay nada en ese lugar). */
const leerContado = (texto: string) => /^\s*0+([.,]0{1,3})?\s*$/.test(texto) ? 0 : leerCantidad(texto)
const cantidades = computed(() => filas.value.map(f => f.texto.trim() === '' ? null : leerContado(f.texto)))
const cantidadLocal = computed(() => local.value.trim() === '' ? null : leerContado(local.value))
const totalContado = computed(() => cantidades.value.reduce<number>((s, c) => s + (c ?? 0), 0) + (vista.value?.enLocal ? cantidadLocal.value ?? 0 : 0))
const cantidadVendidas = computed(() => vendidas.value.trim() === '' ? 0 : leerContado(vendidas.value))
const vendidasDeMas = computed(() => cantidadVendidas.value !== null && cantidadVendidas.value > totalContado.value)
const faltaCargar = computed(() => cantidades.value.some(c => c === null) || (vista.value?.enLocal && cantidadLocal.value === null) || cantidadVendidas.value === null || vendidasDeMas.value)
const listo = computed(() => !!vista.value && !faltaCargar.value && completo.value && !enviando.value)

async function agregarUbicacion() {
  const codigo = otra.value.trim()
  if (!codigo) return
  error.value = ''
  try {
    const { data } = await http.get('/stock/lectura', { params: { codigo } })
    if (data.tipo !== 'ubicacion') { error.value = data.mensaje ?? `«${codigo}» no es una ubicación.`; return }
    if (filas.value.some(f => f.id === data.ubicacion.id)) { error.value = `${data.ubicacion.codigo} ya está en la lista.`; return }
    filas.value.push({ id: data.ubicacion.id, codigo: data.ubicacion.codigo, esperado: 0, texto: '' })
    otra.value = ''
  } catch (e) { error.value = mensajeError(e) }
}

async function registrar() {
  if (!vista.value || !listo.value) return
  enviando.value = true
  error.value = ''
  try {
    const { data } = await http.post<Resultado>('/stock/contar-todo', {
      articuloId: vista.value.articulo.id, revision: vista.value.revision, idLectura, completo: true,
      ubicaciones: filas.value.map((f, i) => ({ ubicacionId: f.id, cantidad: cantidades.value[i] })),
      local: vista.value.enLocal ? cantidadLocal.value : null,
      vendidasSinSalir: cantidadVendidas.value ?? 0, stockDuxVisto: vista.value.stockDux,
    })
    resultado.value = data
  } catch (e) {
    const r = e instanceof AxiosError ? e.response : undefined
    if (r?.status === 409 && r.data?.motivo === 'duxCambio') {
      // Hubo una venta o un movimiento en Dux mientras se contaba: se muestra lo nuevo y hay que volver a confirmar.
      vista.value = { ...vista.value, stockDux: r.data.detalle?.stockDux ?? null, esperado: r.data.detalle?.esperado ?? null }
      cambioDux.value = r.data.title
      completo.value = false
    } else error.value = mensajeError(e)
  }
  finally { enviando.value = false }
}

const signo = (n: number) => (n > 0 ? '+' : '') + verCantidad(n)
</script>

<template>
  <Dialog :visible="!!articuloId" modal header="Contar todo" :style="{ width: '34rem', maxWidth: '96vw' }" data-prueba="contar-todo"
    @update:visible="emit('cerrar', !!resultado)">
    <Message v-if="error" severity="error" role="alert">{{ error }}</Message>
    <Message v-if="cambioDux" severity="warn" role="alert" data-prueba="dux-cambio">{{ cambioDux }}</Message>
    <Message v-if="vista?.sinDux && !resultado" severity="warn">{{ vista.sinDux }} Sin stock de Dux no se calcula la diferencia.</Message>
    <template v-if="vista && !resultado">
      <header class="cabecera">
        <FotoProducto :articulo-id="vista.articulo.id" :nombre="nombreCompleto(vista.articulo)" chica />
        <strong>{{ nombreCompleto(vista.articulo) }}</strong>
      </header>
      <p class="totales">
        <span>Dux espera: <b data-prueba="dux-espera">{{ vista.esperado === null ? 'sin dato' : verCantidad(vista.esperado) }}</b>
          <small v-if="vista.pendiente"> ({{ vista.stockDux === null ? 's/d' : verCantidad(vista.stockDux) }} + {{ verCantidad(vista.pendiente) }} pagado sin retirar)</small></span>
        <span>Ubicado: <b>{{ verCantidad(vista.ubicado) }}</b></span>
      </p>
      <p class="nota">Contá lo que hay de verdad en cada lugar, aunque sea 0.</p>
      <table class="tabla">
        <thead><tr><th>Ubicación</th><th>Tenía</th><th>Hay</th></tr></thead>
        <tbody>
          <tr v-for="(f, i) in filas" :key="f.id" :data-codigo="f.codigo">
            <td>{{ f.codigo }}</td>
            <td>{{ verCantidad(f.esperado) }}</td>
            <td><InputText v-model="f.texto" inputmode="decimal" :aria-label="`Contado en ${f.codigo}`" :invalid="f.texto.trim() !== '' && cantidades[i] === null" size="small" /></td>
          </tr>
          <tr v-if="vista.enLocal" data-codigo="LOCAL">
            <td>En el local</td>
            <td>—</td>
            <td><InputText v-model="local" inputmode="decimal" aria-label="Contado en el local" size="small" /></td>
          </tr>
        </tbody>
      </table>
      <form class="otra" @submit.prevent="agregarUbicacion">
        <InputText v-model="otra" placeholder="Otra ubicación donde hay (escaneala)" aria-label="Otra ubicación" size="small" autocapitalize="characters" />
        <Button type="submit" label="Agregar" size="small" outlined :disabled="!otra.trim()" />
      </form>
      <div class="vendidas">
        <label for="ct-vendidas">¿Hay unidades ya vendidas por Mercado Libre o en el local que todavía no salieron?</label>
        <InputText id="ct-vendidas" v-model="vendidas" inputmode="decimal" size="small" data-prueba="vendidas-sin-salir" :invalid="cantidadVendidas === null || vendidasDeMas" />
        <small class="nota">No cuentes los pedidos de Tienda Nube: ya están en lo pagado sin retirar. Local y depósito son un solo depósito en Dux.</small>
        <small v-if="vendidasDeMas" class="error">No pueden ser más que lo contado.</small>
      </div>
      <p class="totales"><span>Total contado: <b data-prueba="total-contado">{{ verCantidad(totalContado) }}</b></span></p>
      <label class="confirmar"><input v-model="completo" type="checkbox" data-prueba="es-todo"> Esto es todo lo que hay de este producto.</label>
      <small v-if="!completo" class="nota">Sin confirmar, el conteo no se registra ni genera ajustes.</small>
    </template>
    <template v-if="resultado">
      <Message severity="success" role="status" data-prueba="resultado-conteo">
        Conteo registrado: {{ verCantidad(resultado.contadoDeposito) }} en el depósito<template v-if="resultado.contadoLocal !== null"> y {{ verCantidad(resultado.contadoLocal) }} en el local</template><template v-if="resultado.vendidasSinSalir">, menos {{ verCantidad(resultado.vendidasSinSalir) }} vendidas sin salir</template>.
      </Message>
      <ul v-if="resultado.ajustados.length" class="ajustados" data-prueba="ajustados">
        <li v-for="a in resultado.ajustados" :key="a.codigo">{{ a.codigo }}: tenía {{ verCantidad(a.antes) }}, quedó en {{ verCantidad(a.ahora) }} (ajuste).</li>
      </ul>
      <Message v-if="resultado.sinDux" severity="warn">{{ resultado.sinDux }}</Message>
      <Message v-else-if="resultado.ajuste" severity="info" data-prueba="ajuste-pendiente">
        Diferencia con Dux: {{ signo(resultado.ajuste.diferencia) }}. Queda pendiente de aprobación por un Administrador.
      </Message>
      <Message v-else severity="info" data-prueba="sin-diferencia">Coincide con Dux: no hace falta ajustar.</Message>
    </template>
    <template #footer>
      <Button v-if="!resultado" label="Registrar conteo" :disabled="!listo" :loading="enviando" data-prueba="registrar-conteo" @click="registrar" />
      <Button v-else label="Listo" @click="emit('cerrar', true)" />
    </template>
  </Dialog>
</template>

<style scoped>
.cabecera { display: flex; align-items: center; gap: .6rem; margin-bottom: .5rem; }
.vendidas { display: flex; flex-direction: column; gap: .25rem; margin: .6rem 0; }
.vendidas .error { color: var(--p-red-600, #c62828); }
.totales { display: flex; flex-wrap: wrap; gap: .5rem 1.25rem; margin: .5rem 0; }
.nota { color: var(--suave); }
.tabla { width: 100%; border-collapse: collapse; }
.tabla th, .tabla td { text-align: left; padding: .3rem .4rem; border-bottom: 1px solid var(--linea); }
.tabla td:last-child { width: 7rem; }
.otra { display: flex; gap: .5rem; margin: .6rem 0; }
.confirmar { display: flex; gap: .5rem; align-items: center; font-weight: 600; margin-top: .5rem; }
.ajustados { margin: .5rem 0; padding-left: 1.2rem; }
</style>
