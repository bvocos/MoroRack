<script setup lang="ts">
import { onMounted, ref, watch } from 'vue'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import SelectButton from 'primevue/selectbutton'
import { http, mensajeError } from '@/shared/api/httpClient'
import { textoLocal, verCantidad } from '@/stock'

type Tipo = 'sinUbicar' | 'sobrante' | 'sinDato' | 'local'
interface Fila { id: string; codigo: string; nombre: string; talle: string | null; color: string | null; dux: number | null; pendiente: number; ubicado: number; esperado: number | null; diferencia: number | null; enLocal: boolean; local: number | null }
interface Respuesta {
  resumen: { sinUbicar: number; unidadesSinUbicar: number; sobrante: number; unidadesSobrantes: number; sinDato: number; duxNegativo: number; enLocal: number; unidadesEnLocal: number }
  total: number
  filas: Fila[]
}

const tipo = ref<Tipo>('sinUbicar')
const buscar = ref('')
const datos = ref<Respuesta | null>(null)
const error = ref('')
const cargando = ref(false)
const TIPOS = [
  { valor: 'sinUbicar', texto: 'Sin ubicar' },
  { valor: 'sobrante', texto: 'Sobrante' },
  { valor: 'sinDato', texto: 'Dux sin dato' },
  { valor: 'local', texto: 'En el local' },
]
let pedidoActual = 0

async function cargar() {
  const este = ++pedidoActual
  cargando.value = true
  try {
    const { data } = await http.get<Respuesta>('/pedidos/comparacion', { params: { tipo: tipo.value, buscar: buscar.value.trim() || undefined } })
    if (este === pedidoActual) { datos.value = data; error.value = '' }
  } catch (e) {
    if (este === pedidoActual) error.value = mensajeError(e)
  } finally {
    if (este === pedidoActual) cargando.value = false
  }
}

onMounted(cargar)
watch(tipo, cargar)
let espera: number | undefined
watch(buscar, () => { window.clearTimeout(espera); espera = window.setTimeout(cargar, 300) })

const variante = (f: Fila) => [f.talle, f.color].filter(Boolean).join(' · ')
const signo = (n: number | null) => (n === null ? '—' : n > 0 ? `+${verCantidad(n)}` : verCantidad(n))
</script>

<template>
  <h1>Comparación con Dux</h1>
  <p class="nota">
    Lo que debería estar en las ubicaciones es el stock de Dux más lo pagado en Tienda Nube que todavía no se sacó del estante (Dux lo descuenta
    cuando se recibe el pago). «Sin ubicar» es lo que falta guardar; «sobrante», lo ubicado de más. Los artículos que no se guardan no cuentan, y los marcados
    «Local» no quedan sin ubicar: la diferencia está en el local (según Dux, no es un conteo).
  </p>
  <dl v-if="datos" class="resumen">
    <div><dt>Sin ubicar</dt><dd>{{ datos.resumen.sinUbicar }} <small>{{ verCantidad(datos.resumen.unidadesSinUbicar) }} u.</small></dd></div>
    <div><dt>Sobrante</dt><dd>{{ datos.resumen.sobrante }} <small>{{ verCantidad(datos.resumen.unidadesSobrantes) }} u.</small></dd></div>
    <div><dt>Dux sin dato</dt><dd>{{ datos.resumen.sinDato }}</dd></div>
    <div><dt>En el local</dt><dd>{{ datos.resumen.enLocal }} <small>{{ verCantidad(datos.resumen.unidadesEnLocal) }} u. según Dux</small></dd></div>
    <div v-if="datos.resumen.duxNegativo"><dt>Dux en negativo</dt><dd>{{ datos.resumen.duxNegativo }}</dd></div>
  </dl>
  <div class="filtros">
    <SelectButton v-model="tipo" :options="TIPOS" option-label="texto" option-value="valor" :allow-empty="false" aria-label="Qué mostrar" />
    <InputText v-model="buscar" placeholder="Buscar código, nombre, talle o color" aria-label="Buscar" />
  </div>
  <Message v-if="error" severity="error">{{ error }}</Message>
  <p v-if="datos && !datos.filas.length && !cargando" class="nota">No hay diferencias de este tipo.</p>
  <div v-if="datos?.filas.length" class="tabla" :class="{ cargando }">
    <table>
      <thead>
        <tr><th>Artículo</th><th class="n">Dux</th><th class="n">Pagado sin sacar</th><th class="n">Esperado</th><th class="n">Ubicado</th><th class="n">Diferencia</th></tr>
      </thead>
      <tbody>
        <tr v-for="f in datos.filas" :key="f.id" :data-codigo="f.codigo">
          <td><strong>{{ f.codigo }}</strong> {{ variante(f) }}<small>{{ f.nombre }}</small></td>
          <td class="n" :class="{ negativo: (f.dux ?? 0) < 0 }">{{ f.dux === null ? 's/d' : verCantidad(f.dux) }}</td>
          <td class="n">{{ f.pendiente ? verCantidad(f.pendiente) : '' }}</td>
          <td class="n">{{ f.esperado === null ? '—' : verCantidad(f.esperado) }}</td>
          <td class="n">{{ verCantidad(f.ubicado) }}</td>
          <td class="n diferencia">{{ signo(f.diferencia) }}<small v-if="f.enLocal" data-prueba="local">{{ f.local === null ? textoLocal({ cantidad: null, sobrante: 0, sinDato: true }) : textoLocal({ cantidad: f.local, sobrante: Math.max(0, -(f.diferencia ?? 0)), sinDato: false }) }}</small></td>
        </tr>
      </tbody>
    </table>
    <p v-if="datos.total > datos.filas.length" class="nota">Se muestran {{ datos.filas.length }} de {{ datos.total }}: buscá para ver el resto.</p>
  </div>
</template>

<style scoped>
.resumen { display: flex; flex-wrap: wrap; gap: 1rem 2.5rem; margin: 0 0 1rem; }
.resumen dt { color: var(--suave); font-size: .9rem; }
.resumen dd { margin: 0; font-size: 1.5rem; font-weight: 600; font-variant-numeric: tabular-nums; }
.resumen small { font-size: .85rem; font-weight: 400; color: var(--suave); }
.filtros { display: flex; flex-wrap: wrap; gap: .75rem; align-items: center; margin-bottom: 1rem; }
.filtros .p-inputtext { flex: 1 1 16rem; }
.tabla { overflow-x: auto; }
.tabla.cargando { opacity: .6; }
table { width: 100%; border-collapse: collapse; background: #fff; font-size: .95rem; }
th, td { text-align: left; padding: .5rem .6rem; border-bottom: 1px solid var(--linea); vertical-align: top; }
th { font-size: .82rem; color: var(--suave); font-weight: 600; }
td small { display: block; color: var(--suave); }
.n { text-align: right; font-variant-numeric: tabular-nums; white-space: nowrap; }
.negativo { color: #b33; }
.diferencia { font-weight: 700; }
</style>
