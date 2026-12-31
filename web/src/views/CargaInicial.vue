<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import Button from 'primevue/button'
import Checkbox from 'primevue/checkbox'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import SelectButton from 'primevue/selectbutton'
import { http, mensajeError } from '@/shared/api/httpClient'
import { barrasMasChico, distintivos, leerCantidad, nombreCompleto, textoLocal, variante, verCantidad, type ArticuloStock, type DatosLocal } from '@/stock'

/**
 * La carga inicial: lo que falta ubicar según Dux, buscar un producto sin la pistola y guardar «todo lo que falta» de una
 * vez. La lista, la búsqueda y el orden salen del servidor con páginas (son más de 21.000 artículos). Guardar lo hace la
 * pantalla de Stock, por la misma cola que la pistola (reintentos, Deshacer y una sola vez aunque se corte el wifi).
 */
const props = defineProps<{ bloqueado: boolean; puedeMarcar: boolean; puedeConfigurar: boolean }>()
const emit = defineEmits<{
  guardar: [articulo: ArticuloStock, cantidad: number, faltaVista: number | undefined]
  reenfocar: []
}>()

interface Fila { articulo: ArticuloStock; ubicado: number; pendiente: number; falta: number; sobrante: number; local: DatosLocal | null }
interface Avance { ubicados: { productos: number; unidades: number }; enLocal: { productos: number; unidades: number }; porUbicar: { productos: number; unidades: number } }

const pestana = ref<'faltan' | 'buscar' | 'marcados'>('faltan')
/** En «Marcados»: cuál de las dos marcas se ve. */
const marca = ref<'local' | 'noSeGuarda'>('local')
const filtro = ref('')
const orden = ref<'falta' | 'nombre' | 'codigo'>('falta')
/** En «Falta ubicar»: sólo los que tienen hasta esa cantidad por ubicar, para mandar de a varios al local los que tienen pocas. */
const hasta = ref('')
const hastaNumero = computed(() => { const n = leerCantidad(hasta.value); return n !== null && n > 0 ? n : undefined })
const pagina = ref(1)
const porPagina = 20
const filas = ref<Fila[]>([])
/** Si dos se ven iguales (sin código de barras), la marca o la categoría los distingue. */
const extra = computed(() => distintivos(filas.value.map((f) => f.articulo)))
const total = ref(0)
const avance = ref<Avance | null>(null)
const cargando = ref(false)
const error = ref<string | null>(null)
/** Los elegidos para «Local», también los de otras páginas o filtros: se guarda lo necesario para mostrarlos. */
/** `codigo` no se muestra: queda para las pruebas (data-codigo). */
interface Elegido { id: string; codigo: string; nombre: string; variante: string; barras: string | null; visible: string }
const elegido = (a: ArticuloStock): Elegido => ({ id: a.id, codigo: a.codigo, nombre: a.nombre, variante: variante(a), barras: barrasMasChico(a.codigosBarra), visible: nombreCompleto(a) })
const elegidos = ref<Map<string, Elegido>>(new Map())
/** Antes de marcar se revisa la lista completa de elegidos. */
const revisando = ref(false)
const aLaVista = computed(() => new Set(pestana.value === 'faltan' ? filas.value.map(f => f.articulo.id) : []))
/** Los elegidos en «Marcados» para quitarles la marca. */
const desmarcar = ref<Set<string>>(new Set())
const puedeElegir = computed(() => props.puedeMarcar || props.puedeConfigurar)
/** En «Marcados», si quien mira puede quitar la marca que se ve. */
const puedeDesmarcar = computed(() => marca.value === 'local' ? props.puedeMarcar : props.puedeConfigurar)
interface Omitido { id: string; codigo: string; nombre: string; talle: string | null; color: string | null; motivo: string }
/** Los que no se cambiaron, con el motivo. */
const omitidos = ref<Omitido[]>([])
/** Candidatos a «no se guarda» por el nombre: sólo una sugerencia, los confirma una persona. */
const sugeridos = ref<{ filas: Fila[]; total: number } | null>(null)
const fueraDeVista = computed(() => [...elegidos.value.keys()].filter(id => !aLaVista.value.has(id)).length)
const otraCantidad = ref<{ id: string; texto: string } | null>(null)
const marcado = ref<string | null>(null)
const paginas = computed(() => Math.max(1, Math.ceil(total.value / porPagina)))

let pedido = 0
async function cargar() {
  const yo = ++pedido
  const buscar = filtro.value.trim()
  if (pestana.value === 'buscar' && buscar.length < 2) { filas.value = []; total.value = 0; return }
  cargando.value = true
  try {
    const { data } = await http.get('/stock/carga', {
      params: { lista: pestana.value === 'buscar' ? 'todos' : pestana.value === 'marcados' ? marca.value : 'faltan', buscar: buscar || undefined, hasta: pestana.value === 'faltan' ? hastaNumero.value : undefined, orden: orden.value, pagina: pagina.value, porPagina },
    })
    if (yo !== pedido) return
    filas.value = data.articulos
    total.value = data.total
    error.value = null
  } catch (e) {
    if (yo === pedido) error.value = mensajeError(e)
  } finally {
    if (yo === pedido) cargando.value = false
  }
}

async function cargarAvance() {
  try { avance.value = (await http.get<Avance>('/stock/carga/avance')).data } catch { /* es una ayuda */ }
}

/** Después de guardar (acá o con la pistola) se pone al día; si se guarda seguido, una sola vez. */
let espera = 0
function recargar(ya = false) {
  window.clearTimeout(espera)
  espera = window.setTimeout(() => { void cargar(); void cargarAvance() }, ya ? 0 : 800)
}
defineExpose({ recargar })

let tecleo = 0
watch(filtro, () => { window.clearTimeout(tecleo); tecleo = window.setTimeout(() => { pagina.value = 1; void cargar() }, 300) })
// Cambiar de pestaña, orden, filtro o página no suelta los elegidos: quedan en la revisión antes de marcar.
watch([pestana, orden, marca], () => { pagina.value = 1; desmarcar.value = new Set(); void cargar() })
watch(pagina, () => void cargar())
watch(hastaNumero, () => { pagina.value = 1; void cargar() })

/** Elige de una vez los de la página que se ve (por ejemplo, los que tienen pocas unidades), para revisarlos y marcarlos. */
function elegirPagina() {
  const m = new Map(elegidos.value)
  for (const f of filas.value) m.set(f.articulo.id, elegido(f.articulo))
  elegidos.value = m
}

function guardarTodo(f: Fila) {
  emit('guardar', f.articulo, f.falta, f.falta)
}

function guardarOtra(f: Fila) {
  const n = leerCantidad(otraCantidad.value?.texto ?? '')
  if (n === null) { error.value = 'La cantidad no es válida: usá números con coma, hasta tres decimales.'; return }
  otraCantidad.value = null
  error.value = null
  emit('guardar', f.articulo, n, undefined)
}

function elegir(a: ArticuloStock, si: boolean) {
  const m = new Map(elegidos.value)
  if (si) m.set(a.id, elegido(a))
  else m.delete(a.id)
  elegidos.value = m
  if (!m.size) revisando.value = false
}

function sacar(id: string) {
  const m = new Map(elegidos.value)
  m.delete(id)
  elegidos.value = m
  if (!m.size) revisando.value = false
}

function soltarTodos() {
  elegidos.value = new Map()
  revisando.value = false
  emit('reenfocar')
}

const nombreMarca = { local: 'Local', noSeGuarda: '«no se guarda en el depósito»' }

/**
 * Marca los elegidos, después de revisarlos. «Local»: están en el local, no se ubican en el depósito. «No se guarda»: no son
 * mercadería del depósito (envíos, servicios, fletes). Los que no se pueden marcar vuelven con el motivo.
 */
async function marcar(tipo: 'local' | 'noSeGuarda') {
  const ids = [...elegidos.value.keys()]
  try {
    const { data } = tipo === 'local'
      ? await http.put('/stock/articulos/local', { ids, enLocal: true })
      : await http.put('/stock/articulos/no-se-guarda', { ids, noSeGuarda: true })
    marcado.value = `${data.cambiados === 1 ? 'Quedó marcado 1 producto' : `Quedaron marcados ${data.cambiados} productos`} como ${nombreMarca[tipo]}.`
    omitidos.value = data.omitidos
    elegidos.value = new Map()
    revisando.value = false
    recargar(true)
  } catch (e) {
    error.value = mensajeError(e)
  } finally {
    emit('reenfocar')
  }
}

function elegirParaDesmarcar(id: string, si: boolean) {
  const s = new Set(desmarcar.value)
  if (si) s.add(id)
  else s.delete(id)
  desmarcar.value = s
}

/** Quita la marca que se ve en «Marcados»: vuelven a lo que falta ubicar, si Dux dice que hay. */
async function quitarMarca() {
  const ids = [...desmarcar.value]
  try {
    const { data } = marca.value === 'local'
      ? await http.put('/stock/articulos/local', { ids, enLocal: false })
      : await http.put('/stock/articulos/no-se-guarda', { ids, noSeGuarda: false })
    marcado.value = `Se quitó la marca ${nombreMarca[marca.value]} a ${data.cambiados === 1 ? '1 producto' : `${data.cambiados} productos`}.`
    omitidos.value = []
    desmarcar.value = new Set()
    recargar(true)
  } catch (e) {
    error.value = mensajeError(e)
  } finally {
    emit('reenfocar')
  }
}

async function sugerir() {
  try {
    const { data } = await http.get('/stock/carga', { params: { lista: 'sugeridos', orden: 'nombre', porPagina: 100 } })
    sugeridos.value = { filas: data.articulos, total: data.total }
  } catch (e) {
    error.value = mensajeError(e)
  }
}

/** Los sugeridos pasan a elegidos y se abre la revisión: nada se marca sin que una persona lo confirme. */
function elegirSugeridos() {
  const m = new Map(elegidos.value)
  for (const f of sugeridos.value?.filas ?? []) m.set(f.articulo.id, elegido(f.articulo))
  elegidos.value = m
  sugeridos.value = null
  revisando.value = m.size > 0
}

onMounted(() => { void cargar(); void cargarAvance() })
</script>

<template>
  <section class="carga" data-prueba="carga">
    <header>
      <h2>Carga inicial</h2>
      <dl v-if="avance" class="avance" data-prueba="avance">
        <div><dt>Ubicados</dt><dd>{{ verCantidad(avance.ubicados.productos) }} productos · {{ verCantidad(avance.ubicados.unidades) }} u.</dd></div>
        <div><dt>En el local</dt><dd>{{ verCantidad(avance.enLocal.productos) }} productos · {{ verCantidad(avance.enLocal.unidades) }} u. (según Dux)</dd></div>
        <div><dt>Por ubicar</dt><dd>{{ verCantidad(avance.porUbicar.productos) }} productos · {{ verCantidad(avance.porUbicar.unidades) }} u.</dd></div>
      </dl>
    </header>

    <div class="controles">
      <SelectButton v-model="pestana" :options="[{ v: 'faltan', t: 'Falta ubicar' }, { v: 'buscar', t: 'Buscar' }, { v: 'marcados', t: 'Marcados' }]" option-label="t" option-value="v" :allow-empty="false" aria-label="Qué ver" />
      <SelectButton v-if="pestana === 'marcados'" v-model="marca" :options="[{ v: 'local', t: 'Local' }, { v: 'noSeGuarda', t: 'No se guarda' }]" option-label="t" option-value="v" :allow-empty="false" aria-label="Qué marca" data-prueba="que-marca" />
      <InputText :id="pestana === 'buscar' ? 'c-buscar' : 'c-filtro'" v-model="filtro" :placeholder="pestana === 'buscar' ? 'Nombre, código de barras, talle o color' : 'Filtrar por nombre, código de barras, talle o color'"
        autocomplete="off" class="filtro" :aria-label="pestana === 'buscar' ? 'Buscar un producto' : pestana === 'marcados' ? 'Filtrar los marcados' : 'Filtrar lo que falta ubicar'" />
      <select v-if="pestana === 'faltan'" v-model="orden" class="p-inputtext orden" aria-label="Orden">
        <option value="falta">Lo que más falta primero</option>
        <option value="nombre">Por nombre</option>
        <option value="codigo">Por modelo</option>
      </select>
      <label v-if="pestana === 'faltan'" class="hasta">Hasta <InputText v-model="hasta" inputmode="decimal" autocomplete="off" class="cantidad" placeholder="todas" aria-label="Hasta cuántas unidades por ubicar" data-prueba="hasta" /> unidades</label>
      <Button v-if="puedeMarcar && pestana === 'faltan' && hastaNumero && filas.length" :label="`Elegir los ${filas.length} de la página`" icon="pi pi-check-square" severity="secondary" text data-prueba="elegir-pagina" @click="elegirPagina" />
    </div>

    <Message v-if="error" severity="error" class="aviso">{{ error }}</Message>
    <Message v-if="marcado" severity="success" class="aviso" role="status" @close="marcado = null">{{ marcado }}</Message>
    <Message v-if="omitidos.length" severity="warn" class="aviso" data-prueba="omitidos" @close="omitidos = []">
      {{ omitidos.length === 1 ? 'No se marcó 1:' : `No se marcaron ${omitidos.length}:` }}
      <ul class="omitidos">
        <li v-for="o in omitidos" :key="o.id" :data-codigo="o.codigo"><b>{{ [o.codigo, o.talle, o.color].filter(Boolean).join(' ') }}</b> {{ o.nombre }}: {{ o.motivo }}</li>
      </ul>
    </Message>
    <div v-if="puedeConfigurar && pestana === 'faltan' && !sugeridos && !revisando" class="sugerir">
      <Button label="Sugerir candidatos a «no se guarda»" icon="pi pi-lightbulb" severity="secondary" text data-prueba="sugerir" @click="sugerir" />
    </div>
    <section v-if="sugeridos" class="revision" data-prueba="sugeridos" aria-labelledby="titulo-sugeridos">
      <h3 id="titulo-sugeridos">Candidatos a «no se guarda en el depósito»</h3>
      <template v-if="sugeridos.filas.length">
        <p>Por el nombre (envío, servicio, flete) pueden no ser mercadería del depósito. No se marca nada solo: elegilos y revisalos antes de marcar.</p>
        <ul>
          <li v-for="f in sugeridos.filas" :key="f.articulo.id" data-prueba="sugerido" :data-codigo="f.articulo.codigo">
            <span><strong>{{ f.articulo.nombre }}</strong> <small>{{ [variante(f.articulo), barrasMasChico(f.articulo.codigosBarra)].filter(Boolean).join(' · ') }}</small></span>
          </li>
        </ul>
        <small v-if="sugeridos.total > sugeridos.filas.length">Se muestran {{ sugeridos.filas.length }} de {{ verCantidad(sugeridos.total) }}.</small>
      </template>
      <p v-else>No hay candidatos por el nombre.</p>
      <div class="botones">
        <Button v-if="sugeridos.filas.length" :label="`Elegir ${sugeridos.filas.length === 1 ? 'este' : `estos ${sugeridos.filas.length}`} y revisar`" icon="pi pi-check-square" data-prueba="elegir-sugeridos" @click="elegirSugeridos" />
        <Button label="Cerrar" severity="secondary" text @click="sugeridos = null; emit('reenfocar')" />
      </div>
    </section>
    <div v-if="puedeElegir && elegidos.size && !revisando" class="marcar">
      <Button :label="`Revisar y marcar ${elegidos.size}`" icon="pi pi-list-check" severity="secondary" data-prueba="revisar-elegidos" @click="revisando = true" />
      <small data-prueba="elegidos-resumen">{{ elegidos.size === 1 ? '1 elegido' : `${elegidos.size} elegidos` }}<template v-if="fueraDeVista">, {{ fueraDeVista === 1 ? '1 no está a la vista' : `${fueraDeVista} no están a la vista` }}</template>. Antes de marcar, se revisan todos.</small>
    </div>
    <section v-if="puedeElegir && revisando && elegidos.size" class="revision" data-prueba="revision" aria-labelledby="titulo-revision">
      <h3 id="titulo-revision">Revisá los elegidos: {{ elegidos.size === 1 ? '1 producto' : `${elegidos.size} productos` }}</h3>
      <p>Salen de lo que falta ubicar. <b>Local</b>: están en el local, no se ubican en el depósito.<template v-if="puedeConfigurar">{{ ' ' }}<b>No se guarda</b>: no son mercadería del depósito (envíos, servicios, fletes).</template> Sacá los que no correspondan.</p>
      <ul>
        <li v-for="e in elegidos.values()" :key="e.id" data-prueba="elegido" :data-codigo="e.codigo">
          <span><strong>{{ e.nombre }}</strong> <small>{{ [e.variante, e.barras].filter(Boolean).join(' · ') }}</small>
            <small v-if="!aLaVista.has(e.id)" class="oculto">(no está a la vista)</small></span>
          <Button label="Sacar" icon="pi pi-times" severity="secondary" text :aria-label="`Sacar ${e.visible}`" @click="sacar(e.id)" />
        </li>
      </ul>
      <div class="botones">
        <Button v-if="puedeMarcar" :label="`Marcar ${elegidos.size} como Local`" icon="pi pi-shop" data-prueba="confirmar-local" @click="marcar('local')" />
        <Button v-if="puedeConfigurar" :label="`Marcar ${elegidos.size} como no se guarda en el depósito`" icon="pi pi-ban" severity="secondary" data-prueba="confirmar-no-se-guarda" @click="marcar('noSeGuarda')" />
        <Button label="Volver a la lista" severity="secondary" text @click="revisando = false; emit('reenfocar')" />
        <Button label="Soltar todos" severity="secondary" text @click="soltarTodos" />
      </div>
    </section>

    <div v-if="pestana === 'marcados' && puedeDesmarcar && desmarcar.size" class="marcar">
      <Button :label="`Quitar la marca a ${desmarcar.size}`" icon="pi pi-undo" severity="secondary" data-prueba="quitar-marca" @click="quitarMarca" />
      <small>Vuelven a lo que falta ubicar, si Dux dice que hay.</small>
    </div>
    <p v-if="pestana === 'buscar' && filtro.trim().length < 2" class="nota">Escribí al menos dos letras: se busca sin importar acentos ni mayúsculas.</p>
    <p v-else-if="!cargando && !filas.length" class="nota">{{ pestana === 'buscar' ? 'No hay productos con eso.' : pestana === 'marcados' ? (marca === 'local' ? 'No hay productos marcados como Local.' : 'No hay productos marcados como «no se guarda».') : 'No falta ubicar nada.' }}</p>
    <ul v-else class="filas" :class="{ cargando }">
      <li v-for="f in filas" :key="f.articulo.id" data-prueba="fila" :data-codigo="f.articulo.codigo">
        <Checkbox v-if="puedeElegir && pestana === 'faltan'" :model-value="elegidos.has(f.articulo.id)" binary :aria-label="`Elegir ${f.articulo.nombre}`"
          @update:model-value="elegir(f.articulo, $event)" />
        <Checkbox v-else-if="pestana === 'marcados' && puedeDesmarcar" :model-value="desmarcar.has(f.articulo.id)" binary :aria-label="`Quitar la marca a ${f.articulo.nombre}`"
          @update:model-value="elegirParaDesmarcar(f.articulo.id, $event)" />
        <div class="producto">
          <strong>{{ f.articulo.nombre }}</strong>
          <small>{{ [variante(f.articulo), barrasMasChico(f.articulo.codigosBarra), extra.get(f.articulo.id)].filter(Boolean).join(' · ') }}</small>
          <small class="numeros">
            Dux: {{ f.articulo.stockDux === null ? 'sin dato' : verCantidad(f.articulo.stockDux) }}
            · Ubicado: {{ verCantidad(f.ubicado) }}
            <template v-if="f.pendiente"> · Pagado sin retirar: {{ verCantidad(f.pendiente) }}</template>
            <template v-if="f.local"> · {{ textoLocal(f.local) }}</template>
            <template v-else-if="f.articulo.noSeGuarda"> · No se guarda en el depósito</template>
            <template v-else-if="f.falta > 0"> · <b>Falta: {{ verCantidad(f.falta) }}</b></template>
            <template v-else-if="f.sobrante > 0"> · <b class="sobra">Sobrante: {{ verCantidad(f.sobrante) }}</b> (más que Dux)</template>
            <template v-else-if="f.articulo.stockDux !== null"> · Todo ubicado</template>
          </small>
        </div>
        <div v-if="!f.articulo.noSeGuarda && pestana !== 'marcados'" class="acciones">
          <form v-if="otraCantidad?.id === f.articulo.id" class="otra" @submit.prevent="guardarOtra(f)">
            <InputText v-model="otraCantidad.texto" inputmode="decimal" autocomplete="off" aria-label="Cantidad a guardar" class="cantidad" autofocus />
            <Button type="submit" label="Guardar" :disabled="bloqueado" />
            <Button label="Cancelar" severity="secondary" text @click="otraCantidad = null; emit('reenfocar')" />
          </form>
          <template v-else>
            <Button v-if="f.falta > 0" :label="`Guardar ${verCantidad(f.falta)}`" icon="pi pi-download" :disabled="bloqueado" data-prueba="guardar-falta" @click="guardarTodo(f)" />
            <Button label="Otra cantidad" severity="secondary" text :disabled="bloqueado" @click="otraCantidad = { id: f.articulo.id, texto: '' }" />
          </template>
        </div>
      </li>
    </ul>
    <nav v-if="paginas > 1" class="paginas" aria-label="Páginas">
      <Button icon="pi pi-chevron-left" text :disabled="pagina <= 1" aria-label="Página anterior" @click="pagina--" />
      <span>Página {{ pagina }} de {{ paginas }} · {{ verCantidad(total) }} productos</span>
      <Button icon="pi pi-chevron-right" text :disabled="pagina >= paginas" aria-label="Página siguiente" @click="pagina++" />
    </nav>
  </section>
</template>

<style scoped>
.carga { display: grid; gap: .6rem; margin-top: 1.25rem; padding: .9rem 1rem; background: #fff; border: 1px solid var(--linea); border-radius: 8px; }
header { display: grid; gap: .4rem; }
h2 { font-size: 1.2rem; margin: 0; }
.avance { display: flex; flex-wrap: wrap; gap: .4rem 1.5rem; margin: 0; }
.avance div { display: grid; }
.avance dt { font-size: var(--letra-min); color: var(--suave); }
.avance dd { margin: 0; font-weight: 600; font-variant-numeric: tabular-nums; }
.controles { display: flex; flex-wrap: wrap; gap: .5rem; align-items: center; }
.filtro { flex: 1 1 14rem; }
.orden { width: auto; }
.hasta { display: inline-flex; align-items: center; gap: .4rem; }
.hasta .cantidad { width: 5rem; }
.aviso { margin: 0; }
.nota { color: var(--suave); margin: 0; }
.marcar { display: flex; flex-wrap: wrap; align-items: center; gap: .5rem 1rem; }
.marcar small { color: var(--suave); }
.revision { display: grid; gap: .4rem; padding: .7rem .8rem; border: 1px solid var(--linea); border-radius: 6px; background: #fafafa; }
.revision h3 { font-size: 1rem; margin: 0; }
.revision p { margin: 0; color: var(--suave); }
.revision ul { list-style: none; margin: 0; padding: 0; display: grid; gap: .15rem; max-height: 18rem; overflow-y: auto; }
.revision li { display: flex; align-items: center; justify-content: space-between; gap: .5rem; }
.revision small { color: var(--suave); }
.revision .oculto { font-style: italic; margin-left: .35rem; }
.omitidos { margin: .25rem 0 0; padding-left: 1.1rem; }
.sugerir { display: flex; }
.revision .botones { display: flex; flex-wrap: wrap; gap: .5rem; }
.filas { list-style: none; margin: 0; padding: 0; border-top: 1px solid var(--linea); }
.filas.cargando { opacity: .6; }
.filas li { display: flex; flex-wrap: wrap; align-items: center; gap: .5rem 1rem; padding: .6rem 0; border-bottom: 1px solid var(--linea); }
.producto { display: grid; flex: 1 1 16rem; min-width: 0; }
.producto small { color: var(--suave); overflow-wrap: anywhere; }
.numeros b { color: var(--tinta); }
.numeros b.sobra { color: #b35c00; }
.acciones { display: flex; flex-wrap: wrap; align-items: center; gap: .3rem; }
.otra { display: flex; gap: .3rem; align-items: center; }
.otra .cantidad { width: 6rem; text-align: right; }
.paginas { display: flex; align-items: center; justify-content: center; gap: .5rem; color: var(--suave); }
@media (max-width: 40rem) {
  .acciones { width: 100%; }
  .acciones :deep(.p-button:first-child) { flex: 1 1 auto; }
}
</style>
