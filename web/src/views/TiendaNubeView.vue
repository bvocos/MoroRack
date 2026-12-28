<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Button from 'primevue/button'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import Password from 'primevue/password'
import Tag from 'primevue/tag'
import { useToast } from 'primevue/usetoast'
import { http, mensajeError } from '@/shared/api/httpClient'
import { cantidad } from '@/dux'
import { MENSAJES_ERROR_CALLBACK } from '@/pedidos'

interface Candidato { id: string; codigo: string; nombre: string; talle: string | null; color: string | null; stock: number | null; activo?: boolean }
interface ProductoPorRevisar {
  idVariante?: number | null; sku: string | null; variante: string | null; nombre: string; motivo: string; pedidos: number; unidades: number
  candidatos?: Candidato[]; sugerido?: string | null
}
interface EntregaDiagnostico { nombre: string | null; retiro: boolean; criterio: string; pedidos: number }
interface Elegida { idVariante: number; articuloId: string; codigo: string; talle: string | null; color: string | null; usuario: string; fechaHora: string }
interface Diagnostico {
  fechaHora: string; pedidos: number; desde: string | null; hasta: string | null; lineas: number
  porCodigo: number; porVariante: number; elegidas: number; noSeGuardan: number; sinUbicar: number
  sinEmparejar: ProductoPorRevisar[]; kits: ProductoPorRevisar[]
  listos: number; conProblemas: number; envio: number; retiro: number; yaEmbalados: number; anulados: number
  parciales?: number; entregas?: EntregaDiagnostico[]
}
interface Conexion {
  modo: 'Portal' | 'AMedida'
  idAplicacion: string | null
  secreto: string | null
  token: string | null
  idTienda: number | null
  nombreTienda: string | null
  alcances: string | null
  conectadaEn: string | null
  activa: boolean
  atrasada: boolean
  revision: { cargaInicialEn: string | null; ultimaRevisionEn: string | null; ultimaExitosaEn: string | null; ultimoError: string | null } | null
  diagnostico: { fechaHora: string; usuario: string; resultado: Diagnostico; vigente: boolean; elegidas?: Elegida[] } | null
  direcciones: Record<'callback' | 'webhooks' | 'privacidadTienda' | 'privacidadClientes' | 'privacidadDatos', string>
  avisosPendientes: number
  avisosConError: number
  pedidosDeDatos: { recibidoEn: string; pedidosJson: string }[]
}

const ruta = useRoute()
const router = useRouter()
const toast = useToast()
const conexion = ref<Conexion | null>(null)
const idAplicacion = ref('')
const secreto = ref('')
const cambiandoAplicacion = ref(false)
const ocupado = ref('')
const error = ref('')
const errorAplicacion = ref('')
const vuelta = ref<{ tipo: 'success' | 'error'; texto: string } | null>(null)
const fecha = new Intl.DateTimeFormat('es-AR', { dateStyle: 'short', timeStyle: 'short', timeZone: 'America/Argentina/Buenos_Aires' })
const verFecha = (f: string | null) => (f ? fecha.format(new Date(f)) : '—')

const DIRECCIONES: { clave: keyof Conexion['direcciones']; texto: string }[] = [
  { clave: 'callback', texto: 'URL de redirección (callback)' },
  { clave: 'privacidadTienda', texto: 'Webhook de privacidad: store/redact' },
  { clave: 'privacidadClientes', texto: 'Webhook de privacidad: customers/redact' },
  { clave: 'privacidadDatos', texto: 'Webhook de privacidad: customers/data_request' },
]

/** «aMedida» es la opción principal; «portal» (OAuth) queda como alternativa, y se muestra sola si ya se conectó así. */
const metodo = ref<'aMedida' | 'portal'>('aMedida')
const idTienda = ref('')
const token = ref('')
const probada = ref<{ idTienda: number; nombre: string; direccion: string | null } | null>(null)
const cambiandoToken = ref(false)
const errorToken = ref('')
const aMedida = computed(() => conexion.value?.modo === 'AMedida' && !!conexion.value.token)

async function actualizar() {
  const primera = !conexion.value
  conexion.value = (await http.get<Conexion>('/tiendanube')).data
  idAplicacion.value = conexion.value.idAplicacion ?? ''
  if (primera && conexion.value.modo === 'Portal' && (conexion.value.token || conexion.value.idAplicacion)) metodo.value = 'portal'
}

// Si cambia el número o el token, hay que volver a probar.
watch([idTienda, token], () => { probada.value = null })

function datosToken() {
  return { idTienda: (idTienda.value || String(conexion.value?.idTienda ?? '')).trim(), token: token.value.trim() }
}

const probarToken = () => hacer('probar', async () => {
  probada.value = null
  probada.value = (await http.post<{ idTienda: number; nombre: string; direccion: string | null }>('/tiendanube/token/probar', datosToken())).data
}, errorToken)

const guardarToken = () => hacer('token', async () => {
  const { data } = await http.put<{ nombre: string; reemplazo: boolean; activa: boolean }>('/tiendanube/token', datosToken())
  token.value = ''
  probada.value = null
  cambiandoToken.value = false
  await actualizar()
  toast.add({ severity: 'success', summary: data.reemplazo ? 'Token reemplazado' : 'Tienda conectada',
    detail: data.reemplazo ? 'Siguen los pedidos y la lectura como estaban.' : 'Ahora hacé el diagnóstico.', life: 3500 })
}, errorToken)

function cancelarToken() {
  token.value = ''
  probada.value = null
  errorToken.value = ''
  cambiandoToken.value = false
}

/** Más de 15 minutos sin una revisión exitosa. */
const textoAtraso = computed(() => {
  const r = conexion.value?.revision
  return r?.ultimaExitosaEn
    ? `Pasaron más de 15 minutos sin una revisión exitosa: la última fue el ${verFecha(r.ultimaExitosaEn)}.`
    : 'Todavía no hubo una revisión exitosa.'
})

async function hacer(nombre: string, accion: () => Promise<void>, mostrar = error) {
  ocupado.value = nombre
  mostrar.value = ''
  try { await accion() } catch (e) { mostrar.value = mensajeError(e) } finally { ocupado.value = '' }
}

onMounted(async () => {
  const { conectada, error: motivo } = ruta.query
  if (conectada) vuelta.value = { tipo: 'success', texto: 'La tienda quedó conectada. Ahora hacé el diagnóstico.' }
  else if (typeof motivo === 'string') vuelta.value = { tipo: 'error', texto: MENSAJES_ERROR_CALLBACK[motivo] ?? 'No se pudo conectar la tienda.' }
  if (conectada || motivo) {
    metodo.value = 'portal'
    await router.replace({ query: {} })
  }
  await hacer('cargar', actualizar)
})

const guardarAplicacion = () => hacer('aplicacion', async () => {
  await http.put('/tiendanube/aplicacion', { idAplicacion: idAplicacion.value.trim(), secreto: secreto.value.trim() || null })
  secreto.value = ''
  cambiandoAplicacion.value = false
  await actualizar()
  toast.add({ severity: 'success', summary: 'Aplicación guardada', life: 2500 })
}, errorAplicacion)

const conectar = () => hacer('conectar', async () => {
  const { data } = await http.post<{ url: string }>('/tiendanube/conectar')
  window.location.assign(data.url)
})

const diagnosticar = () => hacer('diagnostico', async () => {
  await http.post('/tiendanube/diagnostico')
  await actualizar()
})

// ——— Resolver desde el diagnóstico lo que no se empareja solo (se recuerda por la variante de Tienda Nube) ———

const elegidaDe = (f: ProductoPorRevisar) => f.idVariante ? conexion.value?.diagnostico?.elegidas?.find(e => e.idVariante === f.idVariante) : undefined
const busquedas = ref<Record<number, { texto: string; lista: Candidato[] }>>({})
const describir = (c: { codigo: string; talle: string | null; color: string | null }) => [c.codigo, c.talle && `Talle ${c.talle}`, c.color].filter(Boolean).join(' · ')
const candidatosDe = (f: ProductoPorRevisar) => (f.candidatos?.length ? f.candidatos : busquedas.value[f.idVariante ?? 0]?.lista) ?? []

async function buscarCandidatos(f: ProductoPorRevisar) {
  const b = busquedas.value[f.idVariante!] ??= { texto: f.sku ?? f.nombre, lista: [] }
  await hacer(`buscar-${f.idVariante}`, async () => {
    b.lista = (await http.get<{ articulos: Candidato[] }>('/productos', { params: { buscar: b.texto.trim() || undefined } })).data.articulos
  })
}

const elegirVariante = (f: ProductoPorRevisar, c: Candidato) => hacer(`elegir-${f.idVariante}`, async () => {
  const { data } = await http.post<{ lineas: number }>('/tiendanube/diagnostico/elegir', { idVariante: f.idVariante, articuloId: c.id })
  await actualizar()
  toast.add({ severity: 'success', summary: `${f.sku ?? f.nombre}: ${describir(c)}`,
    detail: data.lineas ? `Se aplicó a ${data.lineas} productos de pedidos abiertos.` : 'Se recuerda para los pedidos que lleguen.', life: 3500 })
})

const activar = (activa: boolean) => hacer('activa', async () => {
  const { data } = await http.put<{ webhooks: number }>('/tiendanube/activa', { activa })
  await actualizar()
  toast.add({ severity: 'success', summary: activa ? 'Lectura de pedidos activada' : 'Lectura de pedidos pausada',
    detail: activa && data.webhooks ? `Se dieron de alta ${data.webhooks} webhooks.` : undefined, life: 3000 })
})

const revisar = () => hacer('revisar', async () => {
  const { data } = await http.post<{ leidos: number; nuevos: number; actualizados: number }>('/tiendanube/revisar')
  await actualizar()
  toast.add({ severity: 'success', summary: 'Revisado', detail: `${data.leidos} leídos, ${data.nuevos} nuevos, ${data.actualizados} actualizados.`, life: 3500 })
})

const desconectar = () => hacer('desconectar', async () => {
  if (!window.confirm('¿Desconectar la tienda? Se borra el token y deja de leer pedidos. Los pedidos ya leídos quedan.')) return
  cancelarToken()
  await http.delete('/tiendanube/conexion')
  await actualizar()
})

async function copiar(texto: string) {
  try {
    await navigator.clipboard.writeText(texto)
    toast.add({ severity: 'info', summary: 'Copiado', life: 1500 })
  } catch { /* sin permiso de portapapeles: se selecciona a mano */ }
}

const porcentaje = (n: number, de: number) => (de ? `${Math.round((n * 100) / de)} %` : '—')
const pedidosDe = (json: string) => { try { return (JSON.parse(json) as number[]).join(', ') } catch { return json } }
</script>

<template>
  <h1>Conexión con Tienda Nube</h1>
  <p class="nota">MoroRack lee de Tienda Nube los pedidos pagados para armarlos. Nunca escribe nada en la tienda.</p>
  <Message v-if="vuelta" :severity="vuelta.tipo" data-prueba="vuelta">{{ vuelta.texto }}</Message>
  <Message v-if="error" severity="error">{{ error }}</Message>
  <p v-if="!conexion && !error" class="nota">Cargando…</p>

  <template v-if="conexion">
    <section v-if="metodo === 'aMedida'" data-prueba="a-medida">
      <h2>1. Aplicación a medida</h2>
      <template v-if="aMedida && !cambiandoToken">
        <p class="linea" data-prueba="conectada">
          Conectada a <strong>{{ conexion.nombreTienda }}</strong> (tienda {{ conexion.idTienda }}) con una aplicación a medida, el {{ verFecha(conexion.conectadaEn) }}.
          Token terminado en <strong>{{ conexion.token }}</strong>.
        </p>
        <div class="acciones">
          <Button label="Reemplazar el token" severity="secondary" @click="cambiandoToken = true" />
          <Button label="Desconectar" severity="danger" text :loading="ocupado === 'desconectar'" @click="desconectar" />
        </div>
      </template>
      <template v-else>
        <p class="ayuda">
          Se crea desde el administrador de la tienda, como «aplicación a medida», con permiso de lectura de pedidos y de productos
          (<code>read_orders</code> y <code>read_products</code>). Tienda Nube da el número de tienda y un token de acceso: copialos acá.
          No hace falta App ID, Client Secret ni direcciones.
        </p>
        <p v-if="conexion.token && !aMedida" class="ayuda">Ahora está conectada con una aplicación del portal de socios: el token nuevo la reemplaza, y siguen los pedidos leídos.</p>
        <form class="formulario" @submit.prevent="probada ? guardarToken() : probarToken()">
          <div class="campo">
            <label for="tn-tienda">Número de tienda</label>
            <InputText id="tn-tienda" v-model="idTienda" inputmode="numeric" autocomplete="off" :placeholder="conexion.idTienda ? String(conexion.idTienda) : undefined"
              :required="!conexion.idTienda" fluid />
          </div>
          <div class="campo">
            <label for="tn-token">Token de acceso</label>
            <Password v-model="token" input-id="tn-token" :feedback="false" toggle-mask fluid :input-props="{ autocomplete: 'off', required: true }" />
            <small>Antes de guardarlo se prueba leyendo la tienda, un pedido y un producto. Se guarda cifrado y no se vuelve a mostrar.</small>
          </div>
          <Message v-if="errorToken" severity="error" data-prueba="error-token">{{ errorToken }}</Message>
          <Message v-if="probada" severity="success" data-prueba="probada">
            El token funciona y es de <strong>{{ probada.nombre }}</strong> (tienda {{ probada.idTienda }}<template v-if="probada.direccion">, {{ probada.direccion }}</template>).
            ¿Es la tienda correcta?
          </Message>
          <div class="acciones">
            <Button v-if="!probada" type="submit" label="Probar el token" :loading="ocupado === 'probar'" />
            <template v-else>
              <Button type="submit" label="Sí, es esta tienda: guardar" :loading="ocupado === 'token'" />
              <Button label="No es esta" severity="secondary" text @click="cancelarToken" />
            </template>
            <Button v-if="cambiandoToken" label="Cancelar" severity="secondary" text @click="cancelarToken" />
          </div>
        </form>
      </template>
      <p class="alternativa"><Button label="Usar una aplicación del portal de socios (OAuth)" link @click="metodo = 'portal'" /></p>
    </section>

    <section v-if="metodo === 'portal'">
      <h2>1. Aplicación del portal de socios</h2>
      <Message severity="info" :closable="false">
        Desde el 20/12/2026 Tienda Nube exige que estas aplicaciones tengan una lista de IP permitidas. Si bloquea a MoroRack, se muestra la IP para agregarla.
      </Message>
      <p class="ayuda">Se crea en el portal de socios de Tienda Nube con los permisos <code>read_orders</code> y <code>read_products</code>. Ahí se cargan estas direcciones:</p>
      <dl class="direcciones">
        <div v-for="d in DIRECCIONES" :key="d.clave">
          <dt>{{ d.texto }}</dt>
          <dd><code>{{ conexion.direcciones[d.clave] }}</code> <Button icon="pi pi-copy" text size="small" :aria-label="`Copiar ${d.texto}`" @click="copiar(conexion.direcciones[d.clave])" /></dd>
        </div>
      </dl>
      <p v-if="conexion.idAplicacion && conexion.secreto && !cambiandoAplicacion" class="linea">
        App ID <strong>{{ conexion.idAplicacion }}</strong>, Client Secret terminado en <strong>{{ conexion.secreto }}</strong>.
        <Button label="Cambiarlos" link @click="cambiandoAplicacion = true" />
      </p>
      <form v-else class="formulario" @submit.prevent="guardarAplicacion">
        <div class="campo">
          <label for="tn-app">App ID</label>
          <InputText id="tn-app" v-model="idAplicacion" inputmode="numeric" autocomplete="off" required fluid />
        </div>
        <div class="campo">
          <label for="tn-secreto">Client Secret</label>
          <Password v-model="secreto" input-id="tn-secreto" :feedback="false" toggle-mask fluid :input-props="{ autocomplete: 'off', required: !conexion.secreto }" />
          <small>Se guarda cifrado y no se vuelve a mostrar.{{ conexion.secreto ? ' Vacío, queda el que está.' : '' }}</small>
        </div>
        <Message v-if="errorAplicacion" severity="error">{{ errorAplicacion }}</Message>
        <div class="acciones">
          <Button type="submit" label="Guardar" :loading="ocupado === 'aplicacion'" />
          <Button v-if="conexion.secreto" label="Cancelar" severity="secondary" text @click="cambiandoAplicacion = false" />
        </div>
      </form>
    </section>

    <section v-if="metodo === 'portal' && conexion.idAplicacion && conexion.secreto">
      <h2>2. Tienda</h2>
      <p v-if="aMedida" class="ayuda">Ahora está conectada con una aplicación a medida. Conectar con el portal de socios la reemplaza.</p>
      <p v-else-if="conexion.token" class="linea" data-prueba="conectada">
        Conectada a la tienda <strong>{{ conexion.idTienda }}</strong> el {{ verFecha(conexion.conectadaEn) }}, con los permisos {{ conexion.alcances }}.
      </p>
      <p v-else class="ayuda">Te lleva a Tienda Nube para autorizar la aplicación, y vuelve acá.</p>
      <div class="acciones">
        <Button :label="conexion.token && !aMedida ? 'Volver a conectar' : 'Conectar'" :severity="conexion.token && !aMedida ? 'secondary' : undefined" :loading="ocupado === 'conectar'" @click="conectar" />
        <Button v-if="conexion.token && !aMedida" label="Desconectar" severity="danger" text :loading="ocupado === 'desconectar'" @click="desconectar" />
      </div>
    </section>
    <p v-if="metodo === 'portal'" class="alternativa"><Button label="Usar una aplicación a medida (recomendado)" link @click="metodo = 'aMedida'" /></p>

    <section v-if="conexion.token">
      <h2>3. Diagnóstico</h2>
      <p class="ayuda">Lee los últimos 200 pedidos pagados y los empareja con los productos de Dux, sin guardar ningún pedido.</p>
      <div class="acciones">
        <Button label="Hacer el diagnóstico" :severity="conexion.diagnostico?.vigente ? 'secondary' : undefined" :loading="ocupado === 'diagnostico'" @click="diagnosticar" />
      </div>
      <div v-if="conexion.diagnostico" class="diagnostico" data-prueba="diagnostico">
        <p class="ayuda">
          Del {{ verFecha(conexion.diagnostico.fechaHora) }}, por {{ conexion.diagnostico.usuario }}.
          <strong v-if="!conexion.diagnostico.vigente">Es de antes de la última conexión: hacelo de nuevo.</strong>
        </p>
        <dl>
          <div><dt>Pedidos</dt><dd>{{ cantidad(conexion.diagnostico.resultado.pedidos) }}</dd></div>
          <div><dt>Listos para armar</dt><dd>{{ cantidad(conexion.diagnostico.resultado.listos) }} <small>{{ porcentaje(conexion.diagnostico.resultado.listos, conexion.diagnostico.resultado.pedidos) }}</small></dd></div>
          <div><dt>Con algo por resolver</dt><dd>{{ cantidad(conexion.diagnostico.resultado.conProblemas) }}</dd></div>
          <div><dt>Productos</dt><dd>{{ cantidad(conexion.diagnostico.resultado.lineas) }}</dd></div>
          <div><dt>Por código</dt><dd>{{ cantidad(conexion.diagnostico.resultado.porCodigo) }}</dd></div>
          <div><dt>Por talle o color</dt><dd>{{ cantidad(conexion.diagnostico.resultado.porVariante) }}</dd></div>
          <div><dt>Elegidos a mano</dt><dd>{{ cantidad(conexion.diagnostico.resultado.elegidas) }}</dd></div>
          <div><dt>Sin ubicar</dt><dd>{{ cantidad(conexion.diagnostico.resultado.sinUbicar) }}</dd></div>
          <div><dt>No se guardan</dt><dd>{{ cantidad(conexion.diagnostico.resultado.noSeGuardan) }}</dd></div>
          <div><dt>Envío / retiro</dt><dd>{{ conexion.diagnostico.resultado.envio }} / {{ conexion.diagnostico.resultado.retiro }}</dd></div>
          <div><dt>Ya embalados</dt><dd>{{ cantidad(conexion.diagnostico.resultado.yaEmbalados) }}</dd></div>
          <div><dt>Anulados</dt><dd>{{ cantidad(conexion.diagnostico.resultado.anulados) }}</dd></div>
          <div v-if="conexion.diagnostico.resultado.parciales"><dt>Embalados o despachados en parte</dt><dd>{{ cantidad(conexion.diagnostico.resultado.parciales) }}</dd></div>
        </dl>
        <template v-if="conexion.diagnostico.resultado.entregas?.length">
          <h3>Formas de entrega</h3>
          <p class="ayuda">Retiro es sólo el retiro en un local de la tienda; una sucursal del correo es un envío. Revisá que cada una esté bien clasificada.</p>
          <div class="tabla" data-prueba="entregas">
            <table>
              <thead><tr><th>Forma de entrega</th><th>Se toma como</th><th>Con qué datos</th><th class="n">Pedidos</th></tr></thead>
              <tbody>
                <tr v-for="(e, i) in conexion.diagnostico.resultado.entregas" :key="i">
                  <td>{{ e.nombre ?? 'Sin nombre' }}</td><td>{{ e.retiro ? 'Retiro en el local' : 'Envío' }}</td><td><small>{{ e.criterio }}</small></td><td class="n">{{ e.pedidos }}</td>
                </tr>
              </tbody>
            </table>
          </div>
        </template>
        <template v-if="conexion.diagnostico.resultado.sinEmparejar.length">
          <h3>Sin emparejar</h3>
          <p class="ayuda">Elegí el artículo de Dux de cada uno: se recuerda por la variante de Tienda Nube, sin esperar a que llegue un pedido. La sugerencia sale del talle o el color del nombre: confirmala vos.</p>
          <ul class="porResolver">
            <li v-for="(f, i) in conexion.diagnostico.resultado.sinEmparejar" :key="f.idVariante ?? i" data-prueba="sin-emparejar" :data-variante="f.idVariante ?? ''">
              <div class="cabeza">
                <strong>{{ f.sku ?? 'Sin SKU' }}</strong> {{ f.nombre }}<small v-if="f.variante"> · {{ f.variante }}</small>
                <span class="ayuda">{{ f.pedidos }} pedidos · {{ cantidad(f.unidades) }} unidades · {{ f.motivo }}</span>
              </div>
              <p v-if="elegidaDe(f)" class="elegida" data-prueba="elegida">Elegido: {{ describir(elegidaDe(f)!) }}, por {{ elegidaDe(f)!.usuario }}.</p>
              <template v-if="f.idVariante">
                <form v-if="!f.candidatos?.length" class="buscar" @submit.prevent="buscarCandidatos(f)">
                  <InputText :model-value="busquedas[f.idVariante]?.texto ?? f.sku ?? f.nombre" aria-label="Buscar en Dux" size="small"
                    @update:model-value="v => (busquedas[f.idVariante!] ??= { texto: '', lista: [] }).texto = String(v ?? '')" />
                  <Button type="submit" label="Buscar en Dux" size="small" outlined :loading="ocupado === `buscar-${f.idVariante}`" />
                </form>
                <table v-if="candidatosDe(f).length" class="candidatos">
                  <thead><tr><th>Artículo</th><th>Talle</th><th>Color</th><th class="n">Stock</th><th></th></tr></thead>
                  <tbody>
                    <tr v-for="c in candidatosDe(f)" :key="c.id" :class="{ sugerido: c.id === f.sugerido, inactivo: c.activo === false }" :data-codigo="c.codigo">
                      <td>{{ c.codigo }} <small>{{ c.nombre }}</small> <Tag v-if="c.id === f.sugerido" value="Sugerido" severity="info" /></td>
                      <td>{{ c.talle ?? '—' }}</td><td>{{ c.color ?? '—' }}</td><td class="n">{{ c.stock === null ? 'sin dato' : cantidad(c.stock) }}</td>
                      <td><Button :label="elegidaDe(f)?.articuloId === c.id ? 'Elegido' : 'Elegir'" size="small" :outlined="c.id !== f.sugerido"
                        :disabled="elegidaDe(f)?.articuloId === c.id" :loading="ocupado === `elegir-${f.idVariante}`" @click="elegirVariante(f, c)" /></td>
                    </tr>
                  </tbody>
                </table>
              </template>
            </li>
          </ul>
        </template>
        <template v-for="grupo in [{ titulo: 'Kits (se revisan a mano)', filas: conexion.diagnostico.resultado.kits }]" :key="grupo.titulo">
          <h3 v-if="grupo.filas.length">{{ grupo.titulo }}</h3>
          <div v-if="grupo.filas.length" class="tabla">
            <table>
              <thead><tr><th>SKU</th><th>Producto</th><th>Motivo</th><th class="n">Pedidos</th><th class="n">Unidades</th></tr></thead>
              <tbody>
                <tr v-for="(f, i) in grupo.filas" :key="i">
                  <td>{{ f.sku ?? '—' }}</td>
                  <td>{{ f.nombre }}<small v-if="f.variante"> · {{ f.variante }}</small></td>
                  <td>{{ f.motivo }}</td>
                  <td class="n">{{ f.pedidos }}</td>
                  <td class="n">{{ cantidad(f.unidades) }}</td>
                </tr>
              </tbody>
            </table>
          </div>
        </template>
      </div>
    </section>

    <section v-if="conexion.token">
      <h2>4. Lectura de pedidos</h2>
      <p v-if="conexion.activa" class="linea" data-prueba="activa">
        Activa. Revisa cada 5 minutos los pedidos modificados{{ aMedida ? ' (con una aplicación a medida no hay webhooks: la revisión es la fuente)' : '' }}.
      </p>
      <p v-else class="ayuda">La primera vez trae los pedidos pagados que todavía no se embalaron. Los ya embalados o despachados no entran.</p>
      <dl v-if="conexion.revision?.ultimaRevisionEn" class="revisiones" data-prueba="revisiones">
        <div><dt>Última revisión</dt><dd>{{ verFecha(conexion.revision.ultimaRevisionEn) }}</dd></div>
        <div><dt>Última exitosa</dt><dd>{{ verFecha(conexion.revision.ultimaExitosaEn) }}</dd></div>
      </dl>
      <Message v-if="conexion.atrasada" severity="warn" data-prueba="atrasada">{{ textoAtraso }}</Message>
      <Message v-if="conexion.revision?.ultimoError" severity="warn">{{ conexion.revision.ultimoError }}</Message>
      <Message v-if="conexion.avisosConError" severity="warn">Hay {{ conexion.avisosConError }} avisos de Tienda Nube que no se pudieron procesar todavía.</Message>
      <div class="acciones">
        <Button v-if="!conexion.activa" label="Activar" :disabled="!conexion.diagnostico?.vigente" :loading="ocupado === 'activa'" @click="activar(true)" />
        <template v-else>
          <Button label="Revisar ahora" severity="secondary" :loading="ocupado === 'revisar'" @click="revisar" />
          <Button label="Pausar" severity="secondary" text :loading="ocupado === 'activa'" @click="activar(false)" />
        </template>
        <RouterLink v-if="conexion.activa" to="/pedidos">Ver pedidos</RouterLink>
      </div>
      <small v-if="!conexion.activa && !conexion.diagnostico?.vigente" class="ayuda">Para activar, primero hacé el diagnóstico.</small>

      <template v-if="conexion.pedidosDeDatos.length">
        <h3>Pedidos de datos de compradores</h3>
        <p class="ayuda">Tienda Nube pide los datos que se guardan de estos pedidos. MoroRack guarda sólo el nombre del comprador.</p>
        <ol>
          <li v-for="(p, i) in conexion.pedidosDeDatos" :key="i"><time>{{ verFecha(p.recibidoEn) }}</time><span>Pedidos {{ pedidosDe(p.pedidosJson) || '—' }}</span></li>
        </ol>
      </template>
    </section>
  </template>
</template>

<style scoped>
section { padding: 1.25rem 0 1.5rem; border-top: 1px solid var(--linea); }
.formulario, .linea { max-width: 32rem; }
h2 { font-size: 1.15rem; margin: 0 0 .75rem; }
h3 { font-size: 1rem; margin: 1.5rem 0 .5rem; }
.linea { margin: 0 0 .75rem; }
.ayuda { color: var(--suave); margin: 0 0 .75rem; }
.acciones { display: flex; flex-wrap: wrap; align-items: center; gap: .5rem 1.25rem; }
.acciones a { color: var(--acento); }
.direcciones { display: grid; gap: .5rem; margin: 0 0 1rem; }
.direcciones dt { font-size: .85rem; color: var(--suave); }
.direcciones dd { margin: 0; display: flex; align-items: center; gap: .25rem; overflow-wrap: anywhere; }
.alternativa { margin: .75rem 0 0; }
.alternativa .p-button-link { padding-left: 0; }
.revisiones { display: flex; flex-wrap: wrap; gap: .25rem 2rem; margin: 0 0 .75rem; }
.revisiones dt { font-size: .85rem; color: var(--suave); }
.revisiones dd { margin: 0; font-variant-numeric: tabular-nums; }
.diagnostico { margin-top: 1rem; }
.porResolver { list-style: none; padding: 0; display: grid; gap: .75rem; }
.porResolver > li { border: 1px solid var(--linea); border-radius: 8px; padding: .6rem .8rem; }
.porResolver .cabeza { display: flex; flex-wrap: wrap; gap: .25rem .6rem; align-items: baseline; }
.porResolver .elegida { color: var(--acento); margin: .3rem 0; }
.porResolver .buscar { display: flex; gap: .5rem; margin: .4rem 0; }
.candidatos { width: 100%; border-collapse: collapse; margin-top: .4rem; }
.candidatos th, .candidatos td { text-align: left; padding: .25rem .4rem; border-bottom: 1px solid var(--linea); }
.candidatos .n { text-align: right; }
.candidatos tr.sugerido { background: color-mix(in srgb, var(--acento) 10%, transparent); }
.candidatos tr.inactivo { opacity: .6; }
.diagnostico dl { display: flex; flex-wrap: wrap; gap: 1rem 2.25rem; margin: 0 0 1rem; }
.diagnostico dt { color: var(--suave); font-size: .9rem; }
.diagnostico dd { margin: 0; font-size: 1.4rem; font-weight: 600; font-variant-numeric: tabular-nums; }
.diagnostico dd small { font-size: .85rem; font-weight: 400; color: var(--suave); }
.tabla { overflow-x: auto; }
table { width: 100%; border-collapse: collapse; font-size: .93rem; background: #fff; }
th, td { text-align: left; padding: .45rem .6rem; border-bottom: 1px solid var(--linea); vertical-align: top; }
th { font-size: .82rem; color: var(--suave); font-weight: 600; }
.n { text-align: right; font-variant-numeric: tabular-nums; }
td small { color: var(--suave); }
ol { list-style: none; margin: 0; padding: 0; }
li { display: grid; grid-template-columns: 9.5rem 1fr; gap: .1rem 1rem; padding: .4rem 0; font-size: .93rem; }
time { color: var(--suave); }
@media (max-width: 40rem) { li { grid-template-columns: 1fr; } }
</style>
