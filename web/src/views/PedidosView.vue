<script setup lang="ts">
import SelectorPlanta from '@/deposito/SelectorPlanta.vue'
const pisoPicking=ref('')
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Message from 'primevue/message'
import Tag from 'primevue/tag'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import { recorrido, type DetallePedido } from '@/pedidos'
import { verCantidad } from '@/stock'
import DespachoPedidos from './DespachoPedidos.vue'
import PedidoView from './PedidoView.vue'
import { http, mensajeError } from '@/shared/api/httpClient'
import { sesion } from '@/sesion'
import { antiguedad, ESTADOS, hace, marcas, motivoSinPedidos, textoEntrega, textoEnvioTienda, textoEstado, ultimaRevision, type EstadoPedido, type ListaPedidos } from '@/pedidos'

const ruta = useRoute()
const router = useRouter()
const lista = ref<ListaPedidos | null>(null)
const error = ref('')
const ahora = ref(Date.now())
const estado = computed<EstadoPedido>(() => (ESTADOS.some(e => e.valor === ruta.query.estado) ? ruta.query.estado as EstadoPedido : 'PorPreparar'))
/** «Falta registrar de dónde salió»: los despachados en Tienda Nube sin retiro registrado, de cualquier fecha. */
const registrar = computed(() => ruta.query.registrar === '1')
const porRegistrar = computed(() => lista.value?.pedidos.filter(p => p.salioSinRegistrar && !p.cancelado).length ?? 0)
const pedidos = computed(() => lista.value?.pedidos.filter(p => registrar.value ? p.salioSinRegistrar && !p.cancelado : p.estado === estado.value) ?? [])
const seleccion=ref<string[]>([])
const operarios=ref<Record<string,string>>({})
const operario=ref('')
const procesando=ref(false)
const aviso=ref('')
const grupo=ref<DetallePedido[]>([])
const activo=ref('')
const detalle=ref<InstanceType<typeof PedidoView>>()
const rutaPicking=computed(()=>recorrido(grupo.value,pisoPicking.value))
const asignable=computed(()=>sesion.puede('pedidos.armar') && !registrar.value && ['PorPreparar','Armando'].includes(estado.value))
watch(estado,()=>{ seleccion.value=[] })
onMounted(async()=>{
  if(asignable.value && sesion.puede('pedidos.emparejar')) {
    try {operarios.value=(await http.get('/pedidos/operarios')).data}
    catch(e){aviso.value=mensajeError(e)}
  }
})
async function asignar() {
  if(procesando.value || !seleccion.value.length) return
  procesando.value=true
  aviso.value=''
  try {
    const ids=seleccion.value.slice()
    const {data}=await http.post('/pedidos/lote',{pedidos:ids,operarioId:operario.value||null})
    if(operario.value) aviso.value=ids.length+' pedidos asignados a '+data.operario
    else {
      grupo.value=await Promise.all(ids.map(async id=>(await http.get<DetallePedido>('/pedidos/'+id)).data))
      activo.value=rutaPicking.value[0]?.pedido??ids[0]!
    }
    seleccion.value=[]
    await cargar()
  } catch(e){aviso.value=mensajeError(e)}
  finally {procesando.value=false}
}
function cambiarPedido(id:string) {
  if(detalle.value?.pendiente()) {aviso.value='Terminá la lectura pendiente antes de cambiar.'; return}
  aviso.value=''
  activo.value=id
  if(!id) {grupo.value=[]; void cargar()}
}
function actualizar(p:DetallePedido) {
  grupo.value=grupo.value.map(g=>g.id===p.id?p:g)
}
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
watch([estado, registrar], () => window.scrollTo({ top: 0 }))

// ——— Actualizar ahora (quien arma) ———

const actualizando = ref(false)
async function actualizarAhora() {
  if (actualizando.value) return
  actualizando.value = true
  try {
    const { data } = await http.post<{ revisado: boolean }>('/pedidos/actualizar')
    if (!data.revisado) aviso.value = 'Tienda Nube se revisó hace menos de 30 segundos: se muestra lo último leído.'
    await cargar()
  } catch (e) {
    aviso.value = mensajeError(e)
  } finally {
    actualizando.value = false
  }
}

// ——— Traer un pedido por número (sólo el administrador) ———

interface VistaTraer { numero: number; envio: string; formaEntrega: string | null; retiro: boolean; productos: number; yaEsta: boolean; aviso: string | null }
const traer = ref<{ numero: string; vista: VistaTraer | null; error: string; ocupado: boolean } | null>(null)
const sinPedidos = computed(() => (lista.value?.pedidos.length ?? 1) === 0 ? motivoSinPedidos(lista.value?.tiendaNube) : null)

async function buscarParaTraer() {
  const t = traer.value
  if (!t) return
  const numero = Number(t.numero.trim().replace(/^#/, ''))
  if (!Number.isInteger(numero) || numero <= 0) { t.error = 'Escribí el número del pedido.'; return }
  t.ocupado = true
  t.error = ''
  try {
    // Primero muestra qué se va a traer; con «confirmar», lo trae (y queda en la auditoría).
    if (!t.vista || t.vista.numero !== numero) t.vista = (await http.post<VistaTraer>('/tiendanube/pedidos/traer', { numero })).data
    else {
      const { data } = await http.post<{ id: string; numero: number; aviso: string | null }>('/tiendanube/pedidos/traer', { numero, confirmar: true })
      traer.value = null
      aviso.value = `Se trajo el pedido #${data.numero}.${data.aviso ? ` ${data.aviso}` : ''}`
      await cargar()
    }
  } catch (e) {
    t.error = mensajeError(e)
  } finally {
    if (traer.value) traer.value.ocupado = false
  }
}

const elegir = (e: EstadoPedido) => router.replace({ query: e === 'PorPreparar' ? {} : { estado: e } })
const elegirRegistrar = () => router.replace({ query: { registrar: '1' } })
</script>

<template>
  <Message v-if="aviso" severity="info">{{aviso}}</Message>
  <template v-if="activo">
    <div class="estados">
      <button type="button" @click="cambiarPedido('')">Volver a pedidos</button>
      <button v-for="p in grupo" :key="p.id" :class="{elegido:activo===p.id}" @click="cambiarPedido(p.id)">#{{p.numero}} · {{p.estado}}</button>
    </div>
    <details open>
      <summary>Recorrido sugerido · {{rutaPicking.length}} extracciones</summary>
      <SelectorPlanta pedidos v-model="pisoPicking"/>
      <div class="paradas">
        <button v-for="u in rutaPicking" :key="u.linea+u.ubicacion.id" @click="cambiarPedido(u.pedido)">
          {{u.ubicacion.codigo}} · #{{u.numero}} · {{u.producto}} × {{verCantidad(u.reservado!)}}
        </button>
      </div>
    </details>
    <PedidoView ref="detalle" :key="activo" :pedido-id="activo" @actualizado="actualizar"/>
  </template>
  <template v-else>
  <div class="encabezado">
    <div>
      <h1>Pedidos</h1>
      <p class="nota">Los pagados de Tienda Nube, del más viejo al más nuevo.</p>
      <p v-if="ultimaRevision(lista?.tiendaNube, ahora)" class="nota" data-prueba="ultima-revision">{{ ultimaRevision(lista?.tiendaNube, ahora) }} · la lista se actualiza sola cada 30 segundos</p>
    </div>
    <div class="acciones-encabezado">
      <Button v-if="sesion.puede('pedidos.armar') && lista?.tiendaNube && !['sinConectar','sinActivar'].includes(lista.tiendaNube.estado)" label="Actualizar ahora" icon="pi pi-refresh" size="small" outlined
        :loading="actualizando" data-prueba="actualizar" @click="actualizarAhora" />
      <Button v-if="sesion.esAdministrador()" label="Traer un pedido" size="small" outlined data-prueba="traer" @click="traer = { numero: '', vista: null, error: '', ocupado: false }" />
      <RouterLink v-if="sesion.puede('stock.ver')" to="/stock/comparacion" class="enlace">Comparar con Dux</RouterLink>
    </div>
  </div>
  <Message v-if="sinPedidos" :severity="lista?.tiendaNube?.estado === 'alDia' ? 'success' : lista?.tiendaNube?.estado === 'conError' ? 'error' : 'warn'" data-prueba="sin-pedidos">{{ sinPedidos }}</Message>
  <Dialog :visible="!!traer" modal header="Traer un pedido de Tienda Nube" :style="{ width: '28rem', maxWidth: '96vw' }" @update:visible="traer = null">
    <form v-if="traer" class="formulario" data-prueba="dialogo-traer" @submit.prevent="buscarParaTraer">
      <p class="nota">Un pedido pagado que no entró solo, por ejemplo porque en Tienda Nube ya figura embalado. Queda en la auditoría.</p>
      <label for="t-numero">Número del pedido</label>
      <InputText id="t-numero" v-model="traer.numero" inputmode="numeric" autocomplete="off" required fluid autofocus @input="traer.vista = null" />
      <div v-if="traer.vista" class="vista" data-prueba="vista-traer">
        <p>#{{ traer.vista.numero }} · {{ traer.vista.productos }} productos · en Tienda Nube {{ traer.vista.envio }} · {{ textoEntrega(traer.vista) }}</p>
        <p v-if="traer.vista.aviso" class="nota">{{ traer.vista.aviso }}</p>
      </div>
      <Message v-if="traer.error" severity="error">{{ traer.error }}</Message>
      <Button type="submit" :label="traer.vista ? `Traer el pedido #${traer.vista.numero}` : 'Buscar'" :loading="traer.ocupado" />
    </form>
  </Dialog>
  <nav class="estados" aria-label="Estados">
    <button v-for="e in ESTADOS" :key="e.valor" type="button" :class="{ elegido: !registrar && e.valor === estado }" :aria-pressed="!registrar && e.valor === estado" @click="elegir(e.valor)">
      {{ e.texto }} <span class="cuenta">{{ lista?.cuantos[e.valor] ?? '·' }}</span>
    </button>
    <button v-if="porRegistrar || registrar" type="button" class="registrar" :class="{ elegido: registrar }" :aria-pressed="registrar" data-prueba="filtro-registrar" @click="elegirRegistrar">
      Falta registrar de dónde salió <span class="cuenta">{{ porRegistrar }}</span>
    </button>
  </nav>
  <Message v-if="error" severity="error">{{ error }}</Message>
  <p v-if="!lista && !error" class="nota">Cargando…</p>
  <p v-else-if="lista && !pedidos.length" class="nota vacio">{{ registrar ? 'No falta registrar de dónde salió ningún pedido.' : `No hay pedidos ${ESTADOS.find(e => e.valor === estado)?.texto.toLowerCase()}.` }}</p>

  <div v-if="asignable && seleccion.length" class="lote">
    <select v-if="Object.keys(operarios).length" v-model="operario" aria-label="Operario" :disabled="procesando">
      <option value="">Preparar yo</option><option v-for="(nombre,id) in operarios" :key="id" :value="id">{{nombre}}</option>
    </select>
    <Button :label="(operario?'Asignar':'Preparar')+' ('+seleccion.length+')'" :loading="procesando" @click="asignar"/>
    <Button label="Limpiar" text :disabled="procesando" @click="seleccion=[]"/>
  </div>
  <details v-if="estado==='Controlado' && sesion.puede('pedidos.despachar')">
    <summary>Despacho masivo por escaneo</summary>
    <DespachoPedidos :pedidos="pedidos" @recargar="cargar"/>
  </details>
  <ul v-if="pedidos.length" class="pedidos">
    <li v-for="p in pedidos" :key="p.id" :data-numero="p.numero">
      <label v-if="asignable && !p.cancelado && !p.salioSinRegistrar" class="seleccion"><input v-model="seleccion" :value="p.id" type="checkbox" :aria-label="'Seleccionar pedido '+p.numero" :disabled="procesando"></label>
      <RouterLink :to="`/pedidos/${p.id}`">
        <span class="numero">#{{ p.numero }}
          <small v-if="p.despacho && p.estado==='Controlado'">{{p.despacho.parcial?'Parcial':'Pendiente'}} · {{p.despacho.pendientes.length}} por salir {{p.despacho.zona?.codigo}} {{p.despacho.incidenciaSalida?'⚠':''}}</small>
        </span>
        <span class="dato ant"><small>Antigüedad</small>{{ antiguedad(p, ahora) }}</span>
        <span class="dato prod"><small>Productos</small>{{ p.productos }}</span>
        <span class="dato tn" :title="`MoroRack: ${textoEstado(p.estado)} ${hace(p.estadoDesde, ahora)} · Tienda Nube: ${textoEnvioTienda(p.envioTienda)} ${hace(p.envioTiendaDesde, ahora)}`">
          <small>Tienda Nube</small>{{ p.cancelado ? 'Cancelado' : textoEnvioTienda(p.envioTienda) }} <small v-if="p.envioTiendaDesde">{{ hace(p.envioTiendaDesde, ahora) }}</small>
        </span>
        <span class="dato ent"><small>Entrega</small>{{ p.retiro ? 'Retira' : 'Envío' }}<template v-if="p.formaEntrega"> · {{ p.formaEntrega }}</template></span>
        <span class="comprador">{{ p.comprador ?? '' }}</span>
        <span class="marcas"><Tag v-for="m in marcas(p)" :key="m.texto" :severity="m.tipo" :value="m.texto" /></span>
      </RouterLink>
    </li>
  </ul>
  </template>
</template>

<style scoped>
.enlace { color: var(--acento); }
.acciones-encabezado { display: flex; gap: .75rem; align-items: center; flex-wrap: wrap; }
.formulario { display: grid; gap: .6rem; }
.vista { border: 1px solid var(--linea); border-radius: 6px; padding: .5rem .75rem; }
.vista p { margin: .2rem 0; }
.lote {position:sticky;top:0;display:flex;gap:.5rem;background:white;padding:.5rem;flex-wrap:wrap;z-index:2}
.lote select,.paradas button {font:inherit;min-height:44px;border:1px solid var(--linea);background:white;border-radius:6px;padding:.5rem;cursor:pointer}
.paradas {display:flex;gap:.4rem;overflow:auto;margin:.5rem 0}
.paradas button {flex:none;max-width:80vw}
.pedidos li {display:flex;align-items:stretch}
.pedidos a {flex:1;min-width:0}
.seleccion {display:grid;place-items:center;width:40px;cursor:pointer}
.seleccion input {width:20px;height:20px;accent-color:var(--acento)}
.estados { display: flex; flex-wrap: wrap; gap: .4rem; margin: .5rem 0 1rem; }
.estados button { font: inherit; padding: .5rem .85rem; border: 1px solid var(--linea); background: #fff; border-radius: 999px; cursor: pointer; color: var(--tinta); }
.estados button.elegido { background: var(--tinta); color: #fff; border-color: var(--tinta); }
.cuenta { display: inline-block; min-width: 1.5rem; margin-left: .25rem; padding: 0 .35rem; border-radius: 999px; background: #eceae2; color: var(--tinta); font-size: .85rem; font-variant-numeric: tabular-nums; }
.elegido .cuenta { background: #33443e; color: #fff; }
.vacio { padding: 2rem 0; text-align: center; }
.pedidos { list-style: none; margin: 0; padding: 0; display: grid; gap: .5rem; }
.pedidos a { display: grid; grid-template-columns: 6rem 7rem 6rem 8rem 8rem 1fr; grid-template-areas: 'numero ant prod tn ent comprador' 'marcas marcas marcas marcas marcas marcas'; align-items: center;
  gap: .25rem 1rem; padding: .75rem 1rem; background: #fff; border: 1px solid var(--linea); border-radius: 8px; color: inherit; text-decoration: none; }
.pedidos a:hover { border-color: var(--acento); }
.numero { grid-area: numero; font-size: 1.25rem; font-weight: 700; font-variant-numeric: tabular-nums; }
.dato { display: grid; line-height: 1.25; font-variant-numeric: tabular-nums; }
.ant { grid-area: ant; } .prod { grid-area: prod; } .ent { grid-area: ent; } .tn { grid-area: tn; }
.estados button.registrar:not(.elegido) { border-color: #c62828; color: #b71c1c; }
.dato small { color: var(--suave); font-size: var(--letra-min); }
.comprador { grid-area: comprador; color: var(--suave); text-align: right; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.marcas { grid-area: marcas; display: flex; flex-wrap: wrap; gap: .35rem; }
.marcas:empty { display: none; }
@media (max-width: 40rem) {
  .pedidos a { grid-template-columns: 1fr 1fr 1fr; grid-template-areas: 'numero numero comprador' 'ant prod ent' 'tn tn tn' 'marcas marcas marcas'; }
}
</style>
