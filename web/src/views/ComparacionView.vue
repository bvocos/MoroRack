<script setup lang="ts">
import { onMounted, ref, watch } from 'vue'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import SelectButton from 'primevue/selectbutton'
import { http, mensajeError } from '@/shared/api/httpClient'
import { textoLocal, verCantidad } from '@/stock'
import { sesion } from '@/sesion'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'

type Tipo = 'local' | 'sinUbicar' | 'sobrante' | 'sinDato' | 'fisico' | 'reconteo' | 'pendientes' | 'diferencias' | 'todas'
interface Fila {
  enLocal:boolean; local:number|null
  id:string; codigo:string; nombre:string; talle:string|null; color:string|null; barras:string|null; dux:number|null
  pendiente:number; ubicado:number; esperado:number|null; diferencia:number|null; marca:string|null; categoria:string|null
  verificado:number|null; sinVerificar:number; faltanteFisico:number; sobranteFisico:number; ultimoConteo:string|null
  porLocalizar:number|null; excesoLocalizado:number|null; porDevolver:number; salidaSinRegistrar:number
  revision:string|null; responsable:string|null; revisadoEn:string|null; nota:string|null; ultimaVerificacion:string|null
}
interface Respuesta {
  resumen: { enLocal:number; unidadesEnLocal:number; sinUbicar: number; unidadesSinUbicar: number; sobrante: number; unidadesSobrantes: number; sinDato: number; duxNegativo: number; faltantes:number; sobrantes:number }
  sincronizacion:string|null
  marcas:string[]
  categorias:string[]
  sectores:{id:string;nombre:string}[]
  total: number
  filas: Fila[]
}

const tipo = ref<Tipo>('diferencias')
const sector=ref('')
const marca=ref('')
const categoria=ref('')
const parametros=()=>({tipo:tipo.value,buscar:buscar.value.trim()||undefined,sector:sector.value||undefined,marca:marca.value||undefined,categoria:categoria.value||undefined})
const fecha=(valor:string|null)=>valor?new Date(valor).toLocaleString('es-AR'):'Sin registro'
const elegida=ref<Fila|null>(null)
const nota=ref('')
const procesando=ref(false)
const errorRevision=ref('')
const abierta=(f:Fila)=>f.revision==='Reconteo solicitado'
async function revisar() {
  if(!elegida.value || procesando.value || !nota.value.trim()) return
  procesando.value=true
  try {
    await http.post('/pedidos/comparacion/'+elegida.value.id+'/revision',{resolver:abierta(elegida.value),nota:nota.value.trim()})
    elegida.value=null
    await cargar()
  } catch(e) { errorRevision.value=mensajeError(e) }
  finally { procesando.value=false }
}
function celda(v:string|number|null) {
  if(typeof v==='number') return String(v).replace('.',',')
  const texto=v??''
  return '"'+(/^\s*[=+@-]/.test(texto)?"'":'')+texto.replaceAll('"','""')+'"'
}
async function exportar() {
  procesando.value=true
  try {
    const {data}=await http.get<Respuesta>('/pedidos/comparacion',{params:{...parametros(),exportar:true}})
    if(!data.filas.length) { error.value='Sin diferencias para exportar en este filtro.'; return }
    const lineas=['Producto;Talle;Color;Código de barras;Marca;Categoría;Dux;Pagado sin retirar;Por devolver;Salida sin registrar;Esperado;Localizado;Local según Dux;Por localizar;Exceso localizado;Verificado;Sin verificar;Faltante físico;Sobrante físico;Último conteo vigente;Sincronización Dux;Revisión;Responsable;Fecha de revisión']
    for(const f of data.filas) lineas.push([f.nombre,f.talle,f.color,f.barras,f.marca,f.categoria,f.dux,f.pendiente,
      f.porDevolver,f.salidaSinRegistrar,f.esperado,f.ubicado,f.local,f.porLocalizar,f.excesoLocalizado,f.verificado,f.sinVerificar,
      f.faltanteFisico,f.sobranteFisico,fecha(f.ultimoConteo),fecha(data.sincronizacion),f.revision,f.responsable,fecha(f.revisadoEn)].map(celda).join(';'))
    const a=document.createElement('a')
    a.href=URL.createObjectURL(new Blob(['\uFEFF'+lineas.join('\r\n')],{type:'text/csv;charset=utf-8'}))
    a.download='diferencias-inventario.csv'
    a.click()
    setTimeout(()=>URL.revokeObjectURL(a.href),1000)
  } catch(e) {error.value=mensajeError(e)}
  finally {procesando.value=false}
}
const buscar = ref('')
const datos = ref<Respuesta | null>(null)
const error = ref('')
const cargando = ref(false)
const TIPOS = [
  { valor:'diferencias',texto:'Diferencias' },
  { valor:'fisico',texto:'Conteos con desvíos' },
  { valor:'pendientes',texto:'En tránsito' },
  { valor:'reconteo',texto:'Reconteos' },
  { valor: 'sinUbicar', texto: 'Sin ubicar' },
  { valor: 'sobrante', texto: 'Exceso localizado' },
  { valor: 'todas', texto: 'Todas' },
  { valor: 'sinDato', texto: 'Dux sin dato' },
  { valor: 'local', texto: 'En el local' },
]
let pedidoActual = 0

async function cargar() {
  const este = ++pedidoActual
  cargando.value = true
  try {
    const { data } = await http.get<Respuesta>('/pedidos/comparacion', { params: parametros() })
    if (este === pedidoActual) { datos.value = data; error.value = '' }
  } catch (e) {
    if (este === pedidoActual) error.value = mensajeError(e)
  } finally {
    if (este === pedidoActual) cargando.value = false
  }
}

onMounted(cargar)
watch([tipo,marca,categoria,sector], cargar)
let espera: number | undefined
watch(buscar, () => { window.clearTimeout(espera); espera = window.setTimeout(cargar, 300) })

const variante = (f: Fila) => [f.talle, f.color].filter(Boolean).join(' · ')
const signo = (n: number | null) => (n === null ? '—' : n > 0 ? `+${verCantidad(n)}` : verCantidad(n))
</script>

<template>
  <h1>Comparación con Dux</h1>
  <p class="nota">
    Lo que debería estar en las ubicaciones es el stock de Dux más lo pagado en Tienda Nube que todavía no se sacó del estante (Dux lo descuenta
    cuando se recibe el pago). Se descuentan devoluciones pendientes del saldo por localizar y salidas sin registrar del exceso localizado.
    Los faltantes y sobrantes físicos comparan cada conteo vigente con su ubicación. El sector filtra variantes y conserva sus totales del depósito.
    La mercader?a marcada como Local se informa seg?n Dux y no cuenta como pendiente de localizar.
  </p>
  <dl v-if="datos" class="resumen">
    <div><dt>Sin ubicar</dt><dd>{{ datos.resumen.sinUbicar }} <small>{{ verCantidad(datos.resumen.unidadesSinUbicar) }} u.</small></dd></div>
    <div><dt>Exceso localizado</dt><dd>{{ datos.resumen.sobrante }} <small>{{ verCantidad(datos.resumen.unidadesSobrantes) }} u.</small></dd></div>
    <div><dt>Faltante físico</dt><dd>{{verCantidad(datos.resumen.faltantes)}} u.</dd></div>
    <div><dt>Sobrante físico</dt><dd>{{verCantidad(datos.resumen.sobrantes)}} u.</dd></div>
    <div><dt>Dux sin dato</dt><dd>{{ datos.resumen.sinDato }}</dd></div>
    <div><dt>En el local</dt><dd>{{ datos.resumen.enLocal }} <small>{{ verCantidad(datos.resumen.unidadesEnLocal) }} u. según Dux</small></dd></div>
    <div v-if="datos.resumen.duxNegativo"><dt>Dux en negativo</dt><dd>{{ datos.resumen.duxNegativo }}</dd></div>
  </dl>
  <p v-if="datos">Última sincronización exitosa de Dux · {{fecha(datos.sincronizacion)}}</p>
  <div class="filtros">
    <SelectButton v-model="tipo" :options="TIPOS" option-label="texto" option-value="valor" :allow-empty="false" aria-label="Qué mostrar" />
    <InputText v-model="buscar" placeholder="Buscar nombre, código de barras, talle o color" aria-label="Buscar" />
    <select v-model="sector" aria-label="Sector"><option value="">Todos los sectores</option><option v-for="s in datos?.sectores" :key="s.id" :value="s.id">{{s.nombre}}</option></select>
    <select v-model="marca" aria-label="Marca"><option value="">Todas las marcas</option><option v-for="m in datos?.marcas" :key="m">{{m}}</option></select>
    <select v-model="categoria" aria-label="Categoría"><option value="">Todas las categorías</option><option v-for="c in datos?.categorias" :key="c">{{c}}</option></select>
    <Button size="small" label="Actualizar" severity="secondary" @click="cargar"/>
    <Button size="small" label="Exportar diferencias" :disabled="procesando||cargando" @click="exportar"/>
  </div>
  <Dialog :visible="!!elegida" modal header="Revisión de inventario" @update:visible="elegida=null" :style="{width:'30rem',maxWidth:'96vw'}">
    <template v-if="elegida">
      <p>{{[elegida.nombre, variante(elegida), elegida.barras].filter(Boolean).join(' · ')}}</p>
      <p v-if="elegida.nota">{{elegida.nota}}</p>
      <textarea v-model="nota" rows="4" style="width:100%" maxlength="500" :placeholder="abierta(elegida)?'Resolución de la diferencia':'Motivo y ubicaciones a recontar'"/>
      <p>Queda registrado en auditoría. Los saldos se mantienen.</p>
      <Message v-if="errorRevision" severity="error">{{errorRevision}}</Message>
      <Button :label="abierta(elegida)?'Registrar resolución':'Solicitar reconteo'" :disabled="!nota.trim()||procesando" @click="revisar"/>
    </template>
  </Dialog>
  <Message v-if="error" severity="error">{{ error }}</Message>
  <p v-if="datos && !datos.filas.length && !cargando" class="nota">No hay diferencias de este tipo.</p>
  <div v-if="datos?.filas.length" class="tabla" :class="{ cargando }">
    <table>
      <thead>
        <tr><th>Artículo</th><th class="n">Dux</th><th>Movimientos pendientes</th><th class="n">Esperado</th><th class="n">Ubicado</th><th>Localización</th><th>Conteo vigente</th><th>Físico</th><th>Revisión</th></tr>
      </thead>
      <tbody>
        <tr v-for="f in datos.filas" :key="f.id" :data-codigo="f.codigo">
          <td><RouterLink :to="{path:'/stock',query:{articulo:f.id}}">{{ f.nombre }}</RouterLink> {{ variante(f) }}<small v-if="f.barras">{{ f.barras }}</small><small>{{[f.marca,f.categoria].filter(Boolean).join(' · ')}}</small></td>
          <td class="n" :class="{ negativo: (f.dux ?? 0) < 0 }">{{ f.dux === null ? 's/d' : verCantidad(f.dux) }}</td>
          <td><small v-if="f.pendiente">Pagado sin retirar {{verCantidad(f.pendiente)}}</small><small v-if="f.porDevolver">Por devolver {{verCantidad(f.porDevolver)}}</small><small v-if="f.salidaSinRegistrar">Salida sin registrar {{verCantidad(f.salidaSinRegistrar)}}</small></td>
          <td class="n">{{ f.esperado === null ? '—' : verCantidad(f.esperado) }}</td>
          <td class="n">{{ verCantidad(f.ubicado) }}</td>
          <td><small v-if="f.enLocal" data-prueba="local">{{ f.local === null ? textoLocal({ cantidad: null, sobrante: 0, sinDato: true }) : textoLocal({ cantidad: f.local, sobrante: Math.max(0, -(f.diferencia ?? 0)), sinDato: false }) }}</small><template v-else>{{f.porLocalizar?'Pendiente '+verCantidad(f.porLocalizar):f.excesoLocalizado?'Exceso '+verCantidad(f.excesoLocalizado):f.dux===null?'Sin dato':'Sin desvío'}}<small>Esperado − ubicado {{signo(f.diferencia)}}</small></template></td>
          <td>{{f.verificado===null?'Sin conteo vigente':verCantidad(f.verificado)}}<small v-if="f.sinVerificar">Sin verificar {{verCantidad(f.sinVerificar)}}</small><small v-if="f.ultimaVerificacion">Última verificación {{fecha(f.ultimaVerificacion)}}</small></td>
          <td><small v-if="f.faltanteFisico">Faltan {{verCantidad(f.faltanteFisico)}}</small><small v-if="f.sobranteFisico">Sobran {{verCantidad(f.sobranteFisico)}}</small></td>
          <td><small v-if="f.revision">{{f.revision}} · {{f.responsable}} · {{fecha(f.revisadoEn)}}</small>
            <small v-if="f.nota">{{f.nota}}</small>
            <Button v-if="sesion.puede('stock.mover')" text size="small" :label="abierta(f)?'Resolver':'Recontar'" @click="nota='';errorRevision='';elegida=f"/>
          </td>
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
.filtros select { font:inherit; padding:.5rem; border:1px solid #cbd5e1; border-radius:6px; max-width:100%; }
.filtros :deep(.p-selectbutton) { flex-wrap:wrap; }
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
