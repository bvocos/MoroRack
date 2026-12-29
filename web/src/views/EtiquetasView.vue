<script setup lang="ts">
import { plantaActual } from '@/deposito/plantas'
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue'
import { RouterLink } from 'vue-router'
import Button from 'primevue/button'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import { useToast } from 'primevue/usetoast'
import { http, mensajeError } from '@/shared/api/httpClient'
import { code128, rectangulosDe, SILENCIO } from '@/deposito/code128'
import { CAMBIOS_SIN_GUARDAR } from '@/deposito/modelo'
import {
  altoDeLetra, anchoMinimo, detalle, elegirModulo, errorFormato, estanteriaDe, ETIQUETA_PRUEBA, filtrar, FORMATO_A4, FORMATO_ROLLO, grillaA4,
  paginas, ordenFisico, type Filtro, type Etiqueta, type Formato,
} from '@/deposito/etiquetas'

/**
 * Etiquetas de ubicación, impresas desde el navegador con lo que está guardado. Después de imprimir se confirma cuáles
 * salieron bien: sólo esas quedan marcadas como impresas.
 */
const toast = useToast()
const cargando = ref(true)
const errorCarga = ref('')
const version = ref(0)
const todas = ref<Etiqueta[]>([])

async function cargar() {
  cargando.value = true
  try {
    const { data } = await http.get('/deposito/etiquetas',{params:{plantaId:plantaActual()}})
    version.value = data.version
    todas.value = data.etiquetas
    errorCarga.value = ''
  } catch (e) {
    errorCarga.value = mensajeError(e)
  } finally {
    cargando.value = false
  }
}

// ——— El editor con cambios sin guardar (en esta u otra pestaña) ———
const editorSinGuardar = ref(localStorage.getItem(CAMBIOS_SIN_GUARDAR) !== null)
const alCambiarAlmacen = (e: StorageEvent) => { if (e.key === CAMBIOS_SIN_GUARDAR || e.key === null) editorSinGuardar.value = localStorage.getItem(CAMBIOS_SIN_GUARDAR) !== null }

// ——— Qué imprimir ———
const filtro = reactive<Filtro>({ alcance: 'todas', valor: '', soloPendientes: true, tramo:0, nivel:0 })
const sectores = computed(()=>[...new Set(todas.value.filter(e=>e.estanteriaId).map(e=>e.sector??''))].sort())
const pasillos = computed(() => [...new Set(todas.value.flatMap(e => [e.pasillo, e.pasilloB]).filter((p): p is number => p != null))].sort((a, b) => a - b))
const estanterias = computed(() => [...new Set(todas.value.filter((e) => e.estanteriaId).map(estanteriaDe))].sort())
const zonas = computed(() => todas.value.filter((e) => e.zonaId))
watch(() => filtro.alcance, (a) => {
  filtro.valor = a === 'pasillo' ? String(pasillos.value[0] ?? '') : a === 'estanteria' ? (estanterias.value[0] ?? '') : a==='sector' ? sectores.value[0]??'' : ''
})
watch(()=>[filtro.alcance,filtro.valor],()=>{ filtro.tramo=0; filtro.nivel=0 })
watch(()=>filtro.tramo,()=>{ filtro.nivel=0 })
const disponibles = computed(()=>filtrar(todas.value,{...filtro,tramo:0,nivel:0,soloPendientes:false}).filter(e=>e.estanteriaId))
const tramos = computed(()=>[...new Set(disponibles.value.map(e=>e.tramo??1))].sort((a,b)=>a-b))
const niveles = computed(()=>[...new Set(disponibles.value.filter(e=>!filtro.tramo||(e.tramo??1)===filtro.tramo).map(e=>e.nivel).filter((n):n is number=>n!=null))].sort((a,b)=>a-b))
const filtradas = computed(()=>filtrar(todas.value,filtro).sort(ordenFisico))
const seleccion = ref<Set<string>|null>(null)
const consulta = ref('')
const visibles = computed(()=>filtradas.value.filter(e=>e.codigo.toUpperCase().includes(consulta.value.trim().toUpperCase())))
watch(filtro,()=>{ seleccion.value=null; consulta.value='' })
function marcar(id:string) {
  const ids=seleccion.value??new Set(filtradas.value.map(e=>e.id))
  if(ids.has(id)) ids.delete(id)
  else ids.add(id)
  seleccion.value=ids
}
const elegidas = computed(()=>filtradas.value.filter(e=>seleccion.value?.has(e.id)??true))
const copias=ref(1)
const copiasTanda=ref(1)
const cantidad=computed(()=>elegidas.value.length*copias.value)
const vertical=ref(false)
const pendientes = computed(() => todas.value.filter((e) => !e.impresa).length)

// ——— Cómo ———
const formato = reactive<Formato>({ ...FORMATO_ROLLO })
const medidas = reactive({ ancho: String(FORMATO_ROLLO.ancho), alto: String(FORMATO_ROLLO.alto) })
function elegirTipo(tipo: Formato['tipo']) {
  vertical.value=false
  Object.assign(formato, tipo === 'rollo' ? FORMATO_ROLLO : FORMATO_A4)
  Object.assign(medidas, { ancho: String(formato.ancho), alto: String(formato.alto) })
}
function medida(clave: 'ancho' | 'alto') {
  const v = Number(medidas[clave].replace(',', '.'))
  if (Number.isFinite(v)) formato[clave] = Math.round(v * 10) / 10
  medidas[clave] = String(formato[clave]).replace('.', ',')
}
const problemaFormato = computed(() => errorFormato(formato))
const papel=computed(()=>vertical.value?{tipo:formato.tipo,ancho:formato.alto,alto:formato.ancho}:formato)
const grilla = computed(() => grillaA4(papel.value))
const caja=computed(()=>({width:papel.value.ancho+'mm',height:papel.value.alto+'mm',display:'flex',alignItems:'center',justifyContent:'center',overflow:'hidden'}))
const contenido=computed(()=>({width:formato.ancho+'mm',height:formato.alto+'mm',transform:vertical.value?'rotate(90deg)':'none',flex:'none'}))

/** Lo que se va a imprimir: una tanda o la de prueba. */
const tanda = ref<Etiqueta[]>([])
const modulo = computed(() => elegirModulo(elegidas.value.map((e) => e.codigo), formato.ancho))
const masLargo = computed(() => elegidas.value.reduce((a, e) => (e.codigo.length > a.length ? e.codigo : a), ''))
const cantidadPaginas = computed(() => Math.ceil(cantidad.value/(formato.tipo==='rollo'?1:grilla.value.porHoja)))
const motivoNoImprimir = computed(() => {
  if(!Number.isInteger(copias.value)||copias.value<1||copias.value>99) return 'Indicá de 1 a 99 copias por etiqueta.'
  if(formato.tipo==='a4' && !grilla.value.porHoja) return 'La etiqueta no entra en A4 con esa orientación.'
  if (editorSinGuardar.value) return 'El plano tiene cambios sin guardar en el editor. Guardalos o descartalos antes de imprimir: las etiquetas salen de lo guardado.'
  if (problemaFormato.value) return problemaFormato.value
  if (!elegidas.value.length) return 'No hay etiquetas con esa elección.'
  if (modulo.value === null) return `El código más largo, ${masLargo.value}, necesita una etiqueta de al menos ${anchoMinimo(masLargo.value).toLocaleString('es-AR')} mm de ancho para que las barras no bajen de 0,25 mm. Con ${formato.ancho.toLocaleString('es-AR')} mm no entra: elegí una etiqueta más ancha.`
  return ''
})
const fmt = (n: number) => n.toLocaleString('es-AR', { maximumFractionDigits: 3 })

// ——— Dibujo ———
const moduloTanda = ref(0.375)
interface Dibujo { e: Etiqueta; barras: { x: number; ancho: number }[]; modulos: number; letra: number; linea: string }
function dibujar(e: Etiqueta): Dibujo {
  const b = code128(e.codigo)
  return { e, barras: rectangulosDe(b), modulos: b.modulos + 2 * SILENCIO, letra: altoDeLetra(e.codigo, formato), linea: detalle(e) }
}
const hojas = computed(() => paginas(tanda.value.map(dibujar).flatMap(d=>Array<Dibujo>(copiasTanda.value).fill(d)), papel.value))
const inicio=ref(0)
watch(elegidas,()=>{inicio.value=0})
const muestra = computed(() => elegidas.value.slice(inicio.value,inicio.value+6).map(dibujar))
const muestraModulo = computed(() => modulo.value ?? 0.25)
/** Alto de las barras: lo que queda después del código en letra y la línea de abajo. */
const altoBarras = (d: Dibujo) => Math.max(8, formato.alto - d.letra * 1.25 - 4.5 - 2 * 2.5)

// La medida de la página la pone el navegador con @page; se cambia junto con el formato.
let estiloPagina: HTMLStyleElement | null = null
function ponerPagina() {
  if (!estiloPagina) { estiloPagina = document.createElement('style'); estiloPagina.id = 'pagina-etiquetas'; document.head.appendChild(estiloPagina) }
  estiloPagina.textContent = formato.tipo === 'rollo'
    ? `@page { size: ${papel.value.ancho}mm ${papel.value.alto}mm; margin: 0; }`
    : '@page { size: A4 portrait; margin: 0; }'
}

// ——— Imprimir y confirmar ———
const confirmando = ref(false)
const salieronBien = ref<Set<string>>(new Set())
const marcando = ref(false)
const resultado = ref<{ marcadas: number; noMarcadas: { id: string; codigo: string; actual: string | null }[] } | null>(null)

async function imprimir(prueba = false) {
  // Antes de imprimir, que lo guardado no haya cambiado desde que se abrió esta pantalla.
  try {
    const { data } = await http.get('/deposito/etiquetas',{params:{plantaId:plantaActual()}})
    if (data.version !== version.value) {
      version.value = data.version
      todas.value = data.etiquetas
      toast.add({ severity: 'warn', summary: 'El plano cambió desde que abriste esta pantalla', detail: 'Ya está al día. Revisá la elección y volvé a imprimir.', life: 8000 })
      return
    }
  } catch (e) {
    toast.add({ severity: 'error', summary: 'No pude comprobar el plano', detail: mensajeError(e), life: 6000 })
    return
  }
  if (!prueba && motivoNoImprimir.value) return
  const lista = prueba ? [ETIQUETA_PRUEBA] : elegidas.value
  const m = elegirModulo(lista.map((e) => e.codigo), formato.ancho)
  if (m === null) { toast.add({ severity: 'warn', summary: motivoNoImprimir.value || 'La etiqueta de prueba no entra en esa medida.', life: 6000 }); return }
  moduloTanda.value = m
  copiasTanda.value = prueba ? 1 : copias.value
  tanda.value = lista
  ponerPagina()
  // El navegador dibuja la tanda antes de abrir el cuadro de impresión.
  await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)))
  window.print()
  if (prueba) return
  salieronBien.value = new Set(lista.map((e) => e.id))
  resultado.value = null
  confirmando.value = true
}

function alternar(id: string) {
  const s = new Set(salieronBien.value)
  if (s.has(id)) s.delete(id)
  else s.add(id)
  salieronBien.value = s
}

async function marcarImpresas() {
  const lista = tanda.value.filter((e) => salieronBien.value.has(e.id)).map((e) => ({ id: e.id, codigo: e.codigo }))
  if (!lista.length) { confirmando.value = false; return }
  marcando.value = true
  try {
    const { data } = await http.post('/deposito/etiquetas/impresas', { etiquetas: lista })
    resultado.value = data
    if (!data.noMarcadas.length) {
      confirmando.value = false
      toast.add({ severity: 'success', summary: `${data.marcadas} ${data.marcadas === 1 ? 'etiqueta marcada' : 'etiquetas marcadas'} como impresas`, life: 4000 })
    }
    await cargar()
  } catch (e) {
    toast.add({ severity: 'error', summary: 'No se marcaron', detail: mensajeError(e), life: 8000 })
  } finally {
    marcando.value = false
  }
}

onMounted(() => {
  void cargar()
  window.addEventListener('storage', alCambiarAlmacen)
})
onBeforeUnmount(() => {
  window.removeEventListener('storage', alCambiarAlmacen)
  estiloPagina?.remove()
})
</script>

<template>
  <div class="etiquetas">
    <div class="encabezado">
      <div>
        <h1>Etiquetas de ubicación</h1>
        <p class="nota">{{ todas.length }} ubicaciones, {{ pendientes }} sin etiqueta o con el código cambiado.</p>
      </div>
      <RouterLink to="/deposito" class="volver"><i class="pi pi-arrow-left" aria-hidden="true" /> Volver al plano</RouterLink>
    </div>

    <p v-if="cargando" class="nota">Cargando…</p>
    <Message v-else-if="errorCarga" severity="error">{{ errorCarga }}</Message>
    <Message v-else-if="!todas.length" severity="info">Todavía no hay ubicaciones: se generan al guardar el plano con estanterías o zonas.</Message>

    <template v-else>
      <Message v-if="editorSinGuardar" severity="warn" :closable="false">
        Hay cambios del plano sin guardar en el editor. Las etiquetas salen de lo guardado: guardalos (o descartalos) antes de imprimir.
      </Message>

      <div class="columnas">
        <form class="opciones" @submit.prevent="imprimir()">
          <fieldset>
            <legend>Qué imprimir</legend>
            <div class="campo">
              <label for="et-alcance">Ubicaciones</label>
              <select id="et-alcance" v-model="filtro.alcance" class="lista">
                <option value="todas">Todas</option>
                <option value="sector" :disabled="!sectores.length">Un sector</option>
                <option value="pasillo" :disabled="!pasillos.length">Un pasillo</option>
                <option value="estanteria" :disabled="!estanterias.length">Una estantería</option>
                <option value="contenedores">Contenedores y cajones</option>
                <option value="zona" :disabled="!zonas.length">Zonas</option>
              </select>
            </div>
            <div v-if="filtro.alcance==='sector'" class="campo">
              <label for="et-sector">Sector</label>
              <select id="et-sector" v-model="filtro.valor" class="lista"><option v-for="s in sectores" :key="s" :value="s">{{ s || 'Sin sector' }}</option></select>
            </div>
            <div v-if="filtro.alcance === 'pasillo'" class="campo">
              <label for="et-pasillo">Pasillo</label>
              <select id="et-pasillo" v-model="filtro.valor" class="lista"><option v-for="p in pasillos" :key="p" :value="String(p)">Pasillo {{ String(p).padStart(2, '0') }}</option></select>
            </div>
            <div v-else-if="filtro.alcance === 'estanteria'" class="campo">
              <label for="et-estanteria">Estantería</label>
              <select id="et-estanteria" v-model="filtro.valor" class="lista"><option v-for="e in estanterias" :key="e" :value="e">{{ e }}</option></select>
            </div>
            <div v-else-if="filtro.alcance === 'contenedores'" class="campo">
              <label for="et-contenedor">Código</label>
              <select id="et-contenedor" v-model="filtro.valor" class="lista">
                <option value="">Todos</option>
                <option v-for="c in todas.filter(e=>e.contenedor)" :key="c.id" :value="c.codigo">{{ c.codigo }}</option>
              </select>
            </div>
            <div v-else-if="filtro.alcance === 'zona'" class="campo">
              <label for="et-zona">Zona</label>
              <select id="et-zona" v-model="filtro.valor" class="lista">
                <option value="">Todas las zonas</option>
                <option v-for="z in zonas" :key="z.id" :value="z.zonaId!">{{ z.zona }} ({{ z.codigo }})</option>
              </select>
            </div>
            <div v-if="disponibles.length" class="dos">
              <label class="campo">Tramo<select v-model="filtro.tramo" class="lista"><option :value="0">Todos</option><option v-for="n in tramos" :key="n" :value="n">{{ n }}</option></select></label>
              <label class="campo">Nivel<select v-model="filtro.nivel" class="lista"><option :value="0">Todos</option><option v-for="n in niveles" :key="n" :value="n">{{ n }}</option></select></label>
            </div>
            <label class="tilde"><input v-model="filtro.soloPendientes" type="checkbox" /> Sólo las pendientes (nunca impresas o con el código cambiado)</label>
            <details v-if="filtradas.length">
              <summary>Elegir ubicaciones · {{ elegidas.length }} de {{ filtradas.length }}</summary>
              <div class="botones">
                <Button type="button" size="small" text label="Todas" @click="seleccion=null" />
                <Button type="button" size="small" text label="Ninguna" @click="seleccion=new Set<string>()" />
              </div>
              <InputText v-model="consulta" placeholder="Buscar código" aria-label="Buscar código" @keydown.enter.prevent />
              <div class="confirmar">
                <label v-for="et in visibles" :key="et.id" class="tilde">
                  <input type="checkbox" :checked="seleccion?.has(et.id)??true" @change="marcar(et.id)" />
                  <code>{{ et.codigo }}</code> {{ et.impresa?'· Reimpresión':'' }}
                </label>
              </div>
            </details>
          </fieldset>

          <fieldset>
            <legend>En qué papel</legend>
            <div class="tipos" role="radiogroup" aria-label="Papel">
              <label class="tilde"><input type="radio" name="tipo" :checked="formato.tipo === 'rollo'" @change="elegirTipo('rollo')" /> Rollo térmico (una por etiqueta)</label>
              <label class="tilde"><input type="radio" name="tipo" :checked="formato.tipo === 'a4'" @change="elegirTipo('a4')" /> Hoja A4 con varias</label>
            </div>
            <div class="dos">
              <div class="campo"><label for="et-ancho">Ancho de la etiqueta (mm)</label><InputText id="et-ancho" v-model="medidas.ancho" inputmode="decimal" @change="medida('ancho')" /></div>
              <div class="campo"><label for="et-alto">Alto (mm)</label><InputText id="et-alto" v-model="medidas.alto" inputmode="decimal" @change="medida('alto')" /></div>
            </div>
            <div class="dos">
              <label class="campo">Orientación<select v-model="vertical" class="lista"><option :value="false">0°</option><option :value="true">90°</option></select></label>
              <label class="campo">Copias por código<input v-model.number="copias" class="lista" type="number" min="1" max="99" required /></label>
            </div>
            <p v-if="formato.tipo === 'a4' && !problemaFormato" class="nota chico">{{ grilla.columnas }} × {{ grilla.filas }} = {{ grilla.porHoja }} por hoja, sin espacio entre una y otra.</p>
          </fieldset>

          <Message severity="info" :closable="false" class="cien">
            En el cuadro de impresión elegí <strong>escala 100 %</strong> (o «tamaño real»), márgenes <strong>ninguno</strong>, y sacá «ajustar a la página».
            <template v-if="formato.tipo === 'rollo'"> En la impresora térmica, el papel de {{ fmt(papel.ancho) }} × {{ fmt(papel.alto) }} mm.</template>
            <template v-else> El papel, A4.</template>
          </Message>

          <Message v-if="motivoNoImprimir" severity="warn" :closable="false">{{ motivoNoImprimir }}</Message>
          <p v-else class="resumen">
            {{ cantidad }} {{ cantidad === 1 ? 'etiqueta' : 'etiquetas' }} en {{ cantidadPaginas }} {{ cantidadPaginas === 1 ? 'página' : 'páginas' }}.
            Barra más fina: {{ fmt(modulo!) }} mm.
          </p>
          <div class="botones">
            <Button type="submit" :label="`Imprimir ${cantidad || ''}`.trim()" icon="pi pi-print" :disabled="!!motivoNoImprimir" />
            <Button label="Imprimir una de prueba" icon="pi pi-check-square" severity="secondary" :disabled="editorSinGuardar || !!problemaFormato" title="Con el código más largo posible: para probar la impresora y el lector" @click="imprimir(true)" />
          </div>
        </form>

        <section class="muestra" aria-label="Cómo van a salir">
          <h2>Así van a salir</h2>
          <div v-if="elegidas.length>6" class="botones">
            <Button type="button" text size="small" label="Anterior" :disabled="!inicio" @click="inicio-=6" />
            {{ inicio+1 }}–{{ inicio+muestra.length }} de {{ elegidas.length }}
            <Button type="button" text size="small" label="Siguiente" :disabled="inicio+6>=elegidas.length" @click="inicio+=6" />
          </div>
          <div class="muestras">
            <div v-for="d in muestra" :key="d.e.id" class="en-pantalla" :style="caja">
              <div class="etiqueta" :style="contenido">
              <div class="codigo" :style="{ fontSize: `${d.letra}mm` }">{{ d.e.codigo }}</div>
              <svg :width="`${d.modulos * muestraModulo}mm`" :height="`${altoBarras(d)}mm`" :viewBox="`0 0 ${d.modulos} 1`" preserveAspectRatio="none" shape-rendering="crispEdges" aria-hidden="true">
                <rect x="0" y="0" :width="d.modulos" height="1" fill="#fff" />
                <rect v-for="(r, i) in d.barras" :key="i" :x="r.x" y="0" :width="r.ancho" height="1" fill="#000" />
              </svg>
              <div class="linea">{{ d.linea }}</div>
              </div>
            </div>
          </div>
          <p v-if="!muestra.length" class="nota">Nada para mostrar con esa elección.</p>
        </section>
      </div>
    </template>

    <!-- Lo que sale en el papel: sólo existe al imprimir, fuera de la aplicación. -->
    <Teleport to="body">
      <div class="impresion-etiquetas" :class="formato.tipo">
        <div v-for="(hoja, h) in hojas" :key="h" class="pagina" :style="formato.tipo === 'a4' ? { gridTemplateColumns: `repeat(${grilla.columnas}, ${papel.ancho}mm)`, gridAutoRows: `${papel.alto}mm` } : undefined">
          <div v-for="(d,i) in hoja" :key="i" :style="caja">
            <div class="etiqueta" :style="contenido">
            <div class="codigo" :style="{ fontSize: `${d.letra}mm` }">{{ d.e.codigo }}</div>
            <svg :width="`${d.modulos * moduloTanda}mm`" :height="`${altoBarras(d)}mm`" :viewBox="`0 0 ${d.modulos} 1`" preserveAspectRatio="none" shape-rendering="crispEdges">
              <rect x="0" y="0" :width="d.modulos" height="1" fill="#fff" />
              <rect v-for="(r, i) in d.barras" :key="i" :x="r.x" y="0" :width="r.ancho" height="1" fill="#000" />
            </svg>
            <div class="linea">{{ d.linea }}</div>
            </div>
          </div>
        </div>
      </div>
    </Teleport>

    <Dialog v-model:visible="confirmando" modal header="¿Salieron bien?" :closable="!marcando" :style="{ width: '34rem', maxWidth: '96vw' }">
      <template v-if="!resultado">
        <p>Destildá las que salieron mal (borrosas, cortadas, o que el lector no lee). Sólo las tildadas quedan como impresas.</p>
        <ul class="confirmar">
          <li v-for="e in tanda" :key="e.id"><label class="tilde"><input type="checkbox" :checked="salieronBien.has(e.id)" @change="alternar(e.id)" /> <code>{{ e.codigo }}</code></label></li>
        </ul>
      </template>
      <template v-else>
        <p>Se marcaron {{ resultado.marcadas }}. Estas no, porque el plano cambió entre imprimir y confirmar:</p>
        <ul class="confirmar">
          <li v-for="n in resultado.noMarcadas" :key="n.id">
            <code>{{ n.codigo }}</code>
            <span v-if="n.actual"> ahora es <code>{{ n.actual }}</code>: reimprimila.</span>
            <span v-else> ya no existe: no la pegues.</span>
          </li>
        </ul>
      </template>
      <template #footer>
        <template v-if="!resultado">
          <Button label="No marcar ninguna" severity="secondary" text :disabled="marcando" @click="confirmando = false" />
          <Button :label="`Salieron bien (${salieronBien.size})`" icon="pi pi-check" :loading="marcando" @click="marcarImpresas" />
        </template>
        <Button v-else label="Entendido" @click="confirmando = false" />
      </template>
    </Dialog>
  </div>
</template>

<style scoped>
.etiquetas { display: grid; gap: .9rem; }
.volver { display: inline-flex; gap: .4rem; align-items: center; text-decoration: none; font-weight: 600; }
.columnas { display: grid; grid-template-columns: minmax(18rem, 26rem) minmax(0, 1fr); gap: 1.25rem; align-items: start; }
.opciones { display: grid; gap: .8rem; }
fieldset { border: 1px solid var(--linea); border-radius: 8px; padding: .7rem .8rem .8rem; margin: 0; display: grid; gap: .6rem; background: #fff; }
legend { font-weight: 700; padding: 0 .3rem; }
.campo { display: grid; gap: .25rem; }
.campo label { font-size: .88rem; }
.dos { display: grid; grid-template-columns: 1fr 1fr; gap: .6rem; }
.dos .p-inputtext { width: 100%; }
.lista { font: inherit; border: 1px solid #cbd5e1; border-radius: 6px; background: #fff; color: inherit; min-height: 2.4rem; padding: .4rem .55rem; }
.tilde { display: flex; gap: .45rem; align-items: center; font-size: .92rem; cursor: pointer; }
.tipos { display: grid; gap: .35rem; }
.resumen { margin: 0; font-weight: 600; }
.botones { display: flex; flex-wrap: wrap; gap: .5rem; }
.chico { font-size: .85rem; }
.muestra h2 { font-size: 1.05rem; margin: 0 0 .6rem; }
.muestras { display: flex; flex-wrap: wrap; gap: .8rem; }
.en-pantalla { box-shadow: 0 1px 4px #0003; outline: 1px dashed #b9b3a3; }
.confirmar { max-height: 18rem; overflow: auto; padding-left: 0; list-style: none; display: grid; gap: .2rem; }
.confirmar code { font-weight: 700; }
@media (max-width: 52rem) { .columnas { grid-template-columns: 1fr; } }
</style>

<style>
/* La etiqueta, igual en pantalla y en papel: negro sobre blanco, nada escalado. */
.etiqueta { box-sizing: border-box; background: #fff; color: #000; padding: 2.5mm 2mm; display: flex; flex-direction: column; align-items: center; justify-content: space-between; overflow: hidden; }
.etiqueta .codigo { font-family: ui-monospace, 'Cascadia Mono', Consolas, 'Liberation Mono', monospace; font-weight: 700; line-height: 1; letter-spacing: .02em; white-space: nowrap; }
.etiqueta svg { display: block; flex: none; }
.etiqueta .linea { font-family: system-ui, sans-serif; font-size: 3mm; line-height: 1.1; text-align: center; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; max-width: 100%; }
.impresion-etiquetas { display: none; }
@media print {
  body > *:not(.impresion-etiquetas) { display: none !important; }
  .impresion-etiquetas { display: block; }
  .impresion-etiquetas .pagina { break-after: page; page-break-after: always; }
  .impresion-etiquetas .pagina:last-child { break-after: auto; page-break-after: auto; }
  .impresion-etiquetas.a4 .pagina { display: grid; width: 210mm; height: 297mm; justify-content: center; align-content: center; overflow: hidden; }
  .impresion-etiquetas * { -webkit-print-color-adjust: exact; print-color-adjust: exact; }
}
</style>
