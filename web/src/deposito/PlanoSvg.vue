<script setup lang="ts">
import { plantaActual } from '@/deposito/plantas'
import { computed, nextTick, onMounted, onBeforeUnmount, reactive, ref, watch } from 'vue'
import { encerrados } from './edicion'
import ControlesTamano from './ControlesTamano.vue'
import { anclas, centro as anclaCentral, opuesta, type Ancla, type PreviaTamano } from './redimension'
import MuebleSvg from './MuebleSvg.vue'
import { adentro, formaDelPlano, largosDeParedes } from './contorno'
import { ZONAS, codigoEstanteria, type Croquis, type Documento, type Estanteria, type Punto } from './modelo'
import { ficha } from './mobiliario'

/**
 * El plano dibujado en SVG, en metros. Sirve para ver y para editar: arrastra piezas, desplaza y acerca (rueda, mouse o
 * dos dedos) y avisa los toques. No cambia el documento: lo hace quien lo usa, con lo que este componente emite.
 */
import type { PreviaMovimiento } from './movimiento'
const props = withDefaults(defineProps<{
  navegable?: boolean
  tamano?: PreviaTamano | null
  ancla?: Ancla
  ocupacion?:Map<string,string>
  conjunto?: string[]
  herramienta?: 'rectangulo'|'medir'|null
  fijos?: Set<string>
  movimiento?: PreviaMovimiento | null
  documento: Documento
  nivelVisible?: number
  mostrarMedidas?: boolean
  croquis?: Croquis | null
  seleccion?: string | null
  compacta?: boolean
  editable?: boolean
  /** Piezas con algún aviso: se marcan en rojo. */
  marcados?: string[]
  /** «escala»: cada toque marca un punto en lugar de elegir. «contorno»: se mueven, agregan y eligen los puntos del contorno. */
  modo?: 'normal' | 'escala' | 'contorno'
  puntos?: Punto[]
  verticeElegido?: number | null
  /** Un contorno para ver antes de aplicarlo (lo pegado). */
  previa?: Punto[] | null
}>(), { croquis: null, seleccion: null, editable: false, marcados: () => [], modo: 'normal', puntos: () => [], verticeElegido: null, previa: null })

const emit = defineEmits<{
  seleccionar: [id: string | null, sumar?:boolean]
  contexto: [id:string,event:MouseEvent]
  rectangulo: [ids:string[]]
  medida: [inicio:Punto,fin:Punto]
  iniciarTamano: [fija: Ancla]
  cambiarTamano: [delta: Punto]
  terminarTamano: [confirmar: boolean]
  arrastreInicio: [id: string]
  arrastre: [id: string, dx: number, dy: number]
  arrastreFin: [id: string, movido: boolean, cancelado?: boolean]
  punto: [p: Punto]
  elegirVertice: [indice: number | null]
  verticeInicio: [indice: number]
  vertice: [indice: number, p: Punto]
  verticeFin: [indice: number, movido: boolean]
  agregarVertice: [lado: number]
}>()

const svg = ref<SVGSVGElement | null>(null)
const interactivo = computed(() => props.navegable && props.modo === 'normal' && !props.herramienta && !props.tamano)
// El orden de dibujo cambia con la selección. El recorrido conserva el orden del documento.
const piezas = computed(() => [...props.documento.estanterias, ...props.documento.sectores, ...props.documento.zonas])
const foco = ref<string | null>(null)
watch(piezas, async (actuales, anteriores) => {
  const id = foco.value
  if (!id || actuales.some(p => p.id === id) || !svg.value?.contains(document.activeElement)) return
  const indice = anteriores.findIndex(p => p.id === id)
  const vecina = actuales[indice] ?? actuales.at(-1)
  await nextTick()
  if (!svg.value || document.activeElement !== document.body) return
  const destino = (vecina && nodoPieza(vecina.id)) || svg.value
  destino.focus({ preventScroll: true })
})

function nodoPieza(id: string) {
  return svg.value?.querySelector<SVGGElement>(`[data-id="${CSS.escape(id)}"]`)
}
const enfocada = computed(() => foco.value ? piezas.value.find(p => p.id === foco.value) : undefined)
const altoFoco = computed(() => {
  const p = enfocada.value
  return p ? ('profundidad' in p ? p.profundidad : p.largo) : 0
})
const parada = computed(() => {
  const id = enfocada.value?.id ?? props.seleccion
  return piezas.value.find(p => p.id === id)?.id ?? piezas.value[0]?.id
})
const elegidas = computed(() => new Set([props.seleccion, ...(props.conjunto ?? [])]))
function accesibilidad(id: string, nombre: string) {
  if (!interactivo.value) return {}
  return { role: 'button', tabindex: parada.value === id ? 0 : -1, 'aria-label': nombre, 'aria-pressed': elegidas.value.has(id) }
}

function activar(pieza: SVGGElement, sumar: boolean) {
  const id = pieza.dataset.id
  if (!id) return
  const teniaFoco = document.activeElement === pieza
  emit('seleccionar', id, sumar)
  // Vue puede mover el nodo activo al frente durante la edición.
  void nextTick(() => {
    if (teniaFoco && pieza.isConnected && document.activeElement === document.body) pieza.focus({ preventScroll: true })
  })
}

// Los lectores de pantalla pueden activar sin generar eventos de puntero.
function clicAccesible(evento: MouseEvent) {
  if (!interactivo.value || evento.detail !== 0) return
  const pieza = (evento.target as Element).closest<SVGGElement>('.pieza[data-id]')
  if (pieza) activar(pieza, evento.ctrlKey || evento.metaKey)
}

function navegar(evento: KeyboardEvent) {
  const pieza = evento.target
  if (!interactivo.value || !(pieza instanceof SVGGElement) || !pieza.dataset.id || evento.altKey) return
  const lista = piezas.value
  const actual = lista.findIndex(p => p.id === pieza.dataset.id)
  const pasos: Record<string, number> = { ArrowLeft: -1, ArrowUp: -1, ArrowRight: 1, ArrowDown: 1, Home: -actual, End: lista.length - actual - 1 }
  const paso = pasos[evento.key]
  // Al explorar, un atajo de edición no debe alterar otra pieza que quedó seleccionada.
  if (pieza.dataset.id !== props.seleccion && !evento.ctrlKey && !evento.metaKey &&
      ['Delete', 'Backspace', 'r', 'R', 'b', 'B'].includes(evento.key)) {
    evento.preventDefault()
    evento.stopPropagation()
    return
  }
  if (paso === undefined && evento.key !== 'Enter' && evento.key !== ' ') return
  if (paso !== undefined && (evento.shiftKey || evento.ctrlKey || evento.metaKey)) return
  evento.preventDefault()
  evento.stopPropagation()
  if (paso === undefined) {
    if (!evento.repeat) activar(pieza, evento.ctrlKey || evento.metaKey)
    return
  }
  const destino = lista[actual + paso]
  if (!destino) return
  const nodo = nodoPieza(destino.id)
  if (nodo && svg.value) {
    const caja = nodo.getBoundingClientRect()
    const marco = svg.value.getBoundingClientRect()
    if (caja.left < marco.left || caja.right > marco.right || caja.top < marco.top || caja.bottom > marco.bottom)
      mostrar(destino)
    nodo.focus({ preventScroll: true })
  }
}
const vista = reactive({ x: -1, y: -1, w: 12, h: 8 })
// Mantener accesible la pieza activa aunque cubra otra en el borrador.
const ordenVisual = computed(() => {
  const piezas = props.documento.estanterias
  const activa = piezas.find(e => e.id === props.seleccion)
  return activa && props.editable ? [...piezas.filter(e => e.id !== activa.id), activa] : piezas
})
const marcados = computed(() => new Set(props.marcados))
const sectores = computed(() => new Map(props.documento.sectores.map((s) => [s.id, s])))
const plano = computed(() => props.documento.plano)
const urlCroquis = computed(() => props.croquis ? `/api/deposito/croquis?plantaId=${plantaActual()}&h=${props.croquis.huella}` : null)
/** La forma del depósito: el contorno, o el rectángulo si no tiene. */
const forma = computed(() => formaDelPlano(plano.value))
const conContorno = computed(() => !!plano.value.contorno?.length)
// Único por instancia: puede haber dos planos en la página (el 2D y el de respaldo del 3D).
const idForma = `forma-${Math.random().toString(36).slice(2)}`
const caminoForma = computed(() => [forma.value, ...(props.documento.plano.exclusiones ?? [])].map(f => `M ${f.map(p => `${p.x} ${p.y}`).join(' L ')} Z`).join(" "))
/** Todo lo de afuera del depósito, para atenuarlo: un rectángulo enorme con la forma como agujero. */
const caminoAfuera = computed(() => `M -5000 -5000 H 5000 V 5000 H -5000 Z ${caminoForma.value}`)
/** El largo de cada pared, escrito del lado de afuera, en el medio. */
const paredes = computed(() => {
  const f = forma.value
  return largosDeParedes(f).map((largo, i) => {
    const [p, q] = [f[i]!, f[(i + 1) % f.length]!]
    const medio = { x: (p.x + q.x) / 2, y: (p.y + q.y) / 2 }
    let [nx, ny] = [(q.y - p.y) / (largo || 1), -(q.x - p.x) / (largo || 1)]
    if (adentro({ x: medio.x + nx * 0.05, y: medio.y + ny * 0.05 }, f)) [nx, ny] = [-nx, -ny]
    let grados = (Math.atan2(q.y - p.y, q.x - p.x) * 180) / Math.PI
    if (grados > 90 || grados < -90) grados += 180
    return { i, medio, nx, ny, grados, texto: `${largo.toLocaleString('es-AR', { maximumFractionDigits: 2 })} m`, corta: largo < 0.6 }
  })
})

/** Grosor de línea que se ve igual con cualquier acercamiento. */
const trazo = computed(() => {
  const ancho = svg.value?.clientWidth || 800
  return vista.w / ancho
})

// El viewBox se ajusta por el eje más restrictivo, incluso al redimensionar el panel.
const pantalla = ref<{ width: number; height: number }>()
const pixelEtiqueta = computed(() => {
  const caja = pantalla.value
  return caja ? Math.max(vista.w / caja.width, vista.h / caja.height) : trazo.value
})

let vistaManual = false
function encuadrar() {
  vistaManual = false
  const { ancho, largo } = plano.value
  const margen = Math.max(ancho, largo) * 0.06 + 0.5
  const caja = svg.value?.getBoundingClientRect()
  const proporcion = caja && caja.height > 0 ? caja.width / caja.height : 1.5
  let w = ancho + margen * 2
  let h = largo + margen * 2
  if (w / h > proporcion) h = w / proporcion
  else w = h * proporcion
  Object.assign(vista, { x: ancho / 2 - w / 2, y: largo / 2 - h / 2, w, h })
}

function centro(): Punto {
  return { x: vista.x + vista.w / 2, y: vista.y + vista.h / 2 }
}

/** Lleva la vista hasta una pieza, sin cambiar el acercamiento si ya entra. */
function mostrar(p: Punto) {
  vistaManual = true
  Object.assign(vista, { x: p.x - vista.w / 2, y: p.y - vista.h / 2 })
}

defineExpose({ encuadrar, centro, mostrar, cancelarTamano })
let observador:ResizeObserver|undefined
onMounted(()=>{
  encuadrar()
  if(!svg.value) return
  let anterior=svg.value.clientWidth/Math.max(1,svg.value.clientHeight)
  observador=new ResizeObserver(([entrada])=>{
    if(!entrada) return
    const {width,height}=entrada.contentRect
    if(!width||!height) return
    const previa = pantalla.value
    pantalla.value = { width, height }
    if (props.compacta && previa && vistaManual) {
      // Mantener el centro en metros y la escala del gesto al cambiar el área útil.
      const foco = centro()
      const pixel = Math.max(vista.w / previa.width, vista.h / previa.height)
      vista.w = width * pixel
      vista.h = height * pixel
      mostrar(foco)
    } else if (!gesto && (props.compacta || Math.abs(width/height-anterior)>.02)) encuadrar()
    anterior=width/height
  })
  observador.observe(svg.value)
})
onBeforeUnmount(()=>observador?.disconnect())
watch(() => [plano.value.ancho, plano.value.largo], encuadrar)

function aMetros(e: { clientX: number; clientY: number }): Punto {
  const matriz = svg.value?.getScreenCTM()
  if (!matriz) return { x: 0, y: 0 }
  const p = new DOMPoint(e.clientX, e.clientY).matrixTransform(matriz.inverse())
  return { x: p.x, y: p.y }
}

function acercar(factor: number, foco: Punto) {
  vistaManual = true
  const w = Math.min(Math.max(vista.w * factor, 1), 2000)
  const real = w / vista.w
  Object.assign(vista, { x: foco.x - (foco.x - vista.x) * real, y: foco.y - (foco.y - vista.y) * real, w, h: vista.h * real })
}

function rueda(e: WheelEvent) {
  e.preventDefault()
  if (gesto?.tipo === 'tamano') return
  acercar(Math.exp(e.deltaY * 0.0015), aMetros(e))
}

// Punteros apoyados: uno arrastra o desplaza, dos acercan.
const punteros = new Map<number, { x: number; y: number }>()
const seleccionada = computed(() => props.tamano?.pieza ?? props.documento.estanterias.find(e => e.id === props.seleccion))
function cancelarTamano() {
  if (gesto?.tipo !== 'tamano') return
  gesto = null
  emit('terminarTamano', false)
}
let gesto: { tipo: 'tamano'; inicio: Punto } | { tipo: 'vertice'; indice: number; movido: boolean; inicio: { x: number; y: number } } | { tipo: 'pieza'; id: string; inicio: Punto; movido: boolean } | { tipo: 'vista'; inicio: { x: number; y: number }; vista: { x: number; y: number }; recorrido: number; sobrePieza: boolean; toque?:string } | { tipo: 'pellizco'; distancia: number; centro:Punto } | null = null

const dibujo=ref<{a:Punto;b:Punto;id:number;tipo:'medir'|'rectangulo'}>()
watch(()=>[props.herramienta,props.modo],()=>{dibujo.value=undefined})
function contexto(e:MouseEvent) {
  const id=(e.target as Element).closest('.estanteria[data-id]')?.getAttribute('data-id')
  if(id && props.modo==='normal') {e.preventDefault();emit('contexto',id,e)}
}
function apoyar(e: PointerEvent) {
  foco.value = null
  if (e.button !== 0 && e.pointerType === 'mouse') return
  svg.value?.setPointerCapture(e.pointerId)
  punteros.set(e.pointerId, { x: e.clientX, y: e.clientY })
  if (punteros.size === 2) {
    dibujo.value=undefined
    cancelarTamano()
    const [a, b] = [...punteros.values()]
    if (gesto?.tipo === 'pieza') emit('arrastreFin', gesto.id, gesto.movido, true)
    if (gesto?.tipo === 'vertice') emit('verticeFin', gesto.indice, gesto.movido)
    gesto = { tipo: 'pellizco', centro:{x:(a!.x+b!.x)/2,y:(a!.y+b!.y)/2}, distancia: Math.hypot(a!.x - b!.x, a!.y - b!.y) }
    return
  }
  if (props.modo === 'contorno') {
    const destino = e.target as Element
    const vertice = destino.closest('[data-vertice]')?.getAttribute('data-vertice')
    const lado = destino.closest('[data-lado]')?.getAttribute('data-lado')
    if (vertice !== null && vertice !== undefined) {
      gesto = { tipo: 'vertice', indice: Number(vertice), movido: false, inicio: { x: e.clientX, y: e.clientY } }
      emit('elegirVertice', Number(vertice))
      emit('verticeInicio', Number(vertice))
      return
    }
    if (lado !== null && lado !== undefined) { emit('agregarVertice', Number(lado)); gesto = null; return }
  }
  const suma=e.ctrlKey||e.metaKey||e.shiftKey
  const sobre=(e.target as Element).closest('.estanteria[data-id]')?.getAttribute('data-id')
  const tipo=props.herramienta??(suma&&!sobre?'rectangulo':null)
  if(props.modo==='normal' && tipo) {
    dibujo.value={a:aMetros(e),b:aMetros(e),id:e.pointerId,tipo}
    gesto=null
    return
  }
  if(props.modo==='normal' && suma && sobre) { emit('seleccionar',sobre,true); gesto=null; return }
  const control = (e.target as Element).closest('[data-tamano]')
  if (control && props.editable && props.modo === 'normal') {
    gesto = { tipo: 'tamano', inicio: aMetros(e) }
    emit('iniciarTamano', opuesta(anclas[Number(control.getAttribute('data-tamano'))]!))
    return
  }
  const id = (e.target as Element).closest('[data-id]')?.getAttribute('data-id')
  if (props.modo === 'normal' && id) {
    if (props.editable || e.pointerType!=='touch') emit('seleccionar', id)
    if (props.editable && !props.fijos?.has(id)) {
      gesto = { tipo: 'pieza', id, inicio: aMetros(e), movido: false }
      emit('arrastreInicio', id)
      return
    }
  }
  // Sin editar, una pieza también desplaza la vista; un toque corto la deja elegida.
  gesto = { tipo: 'vista', inicio: { x: e.clientX, y: e.clientY }, vista: { x: vista.x, y: vista.y }, recorrido: 0, toque:!props.editable && e.pointerType==='touch'?id??undefined:undefined, sobrePieza: props.modo === 'normal' && !!id }
}

function mover(e: PointerEvent) {
  if (!punteros.has(e.pointerId)) return
  if(dibujo.value?.id===e.pointerId) {dibujo.value.b=aMetros(e);return}
  punteros.set(e.pointerId, { x: e.clientX, y: e.clientY })
  if (gesto?.tipo === 'pellizco' && punteros.size === 2) {
    const [a, b] = [...punteros.values()]
    const distancia = Math.hypot(a!.x - b!.x, a!.y - b!.y)
    const centro={x:(a!.x+b!.x)/2,y:(a!.y+b!.y)/2}
    const fijo=aMetros({clientX:gesto.centro.x,clientY:gesto.centro.y})
    const actual=aMetros({clientX:centro.x,clientY:centro.y})
    vista.x+=fijo.x-actual.x
    vista.y+=fijo.y-actual.y
    if(distancia>0 && gesto.distancia>0) acercar(gesto.distancia/distancia,fijo)
    gesto.centro=centro
    gesto.distancia = distancia
  } else if (gesto?.tipo === 'vertice') {
    if (!gesto.movido && Math.hypot(e.clientX - gesto.inicio.x, e.clientY - gesto.inicio.y) < 4) return
    gesto.movido = true
    emit('vertice', gesto.indice, aMetros(e))
  } else if (gesto?.tipo === 'tamano') {
    const p = aMetros(e)
    emit('cambiarTamano', { x: p.x - gesto.inicio.x, y: p.y - gesto.inicio.y })
  } else if (gesto?.tipo === 'pieza') {
    const p = aMetros(e)
    const [dx, dy] = [p.x - gesto.inicio.x, p.y - gesto.inicio.y]
    if (!gesto.movido && Math.hypot(dx, dy) < trazo.value * 4) return
    gesto.movido = true
    emit('arrastre', gesto.id, dx, dy)
  } else if (gesto?.tipo === 'vista') {
    const escala = vista.w / (svg.value?.clientWidth || 1)
    const [dx, dy] = [e.clientX - gesto.inicio.x, e.clientY - gesto.inicio.y]
    gesto.recorrido = Math.max(gesto.recorrido, Math.hypot(dx, dy))
    if (gesto.recorrido >= 6) vistaManual = true
    Object.assign(vista, { x: gesto.vista.x - dx * escala, y: gesto.vista.y - dy * escala })
  }
}

function soltar(e: PointerEvent) {
  // Tras un toque o arrastre, las flechas vuelven a mover la selección en el editor.
  const activa = document.activeElement
  if (interactivo.value && activa instanceof SVGGElement && svg.value?.contains(activa)) activa.blur()
  if (gesto?.tipo === 'tamano' && e.type === 'pointerup') mover(e)
  if (!punteros.delete(e.pointerId)) return
  const t=dibujo.value
  if(t?.id===e.pointerId) {
    dibujo.value=undefined
    if(e.type==='pointerup') {
      if(t.tipo==='medir') emit('medida',t.a,aMetros(e))
      else emit('rectangulo',encerrados(props.documento.estanterias,t.a,aMetros(e)))
    }
    return
  }
  if (gesto?.tipo === 'tamano') emit('terminarTamano', e.type === 'pointerup')
  if (gesto?.tipo === 'pieza') emit('arrastreFin', gesto.id, gesto.movido, e.type !== 'pointerup')
  if (gesto?.tipo === 'vertice') emit('verticeFin', gesto.indice, gesto.movido)
  // Un toque sin desplazar: en modo escala marca el punto; si no, suelta la selección.
  if (gesto?.tipo === 'vista' && gesto.recorrido < 6) {
    if (props.modo === 'escala') emit('punto', aMetros(e))
    else if (props.modo === 'contorno') emit('elegirVertice', null)
    else if (gesto.toque && e.type==='pointerup') emit('seleccionar',gesto.toque)
    else if (!gesto.sobrePieza) emit('seleccionar', null)
  }
  gesto = null
}

const colorEstanteria = (e: Estanteria) => (e.sectorId && sectores.value.get(e.sectorId)?.color) || '#78909c'
const transformar = (p: { x: number; y: number; rotacion: number }) => `translate(${p.x} ${p.y}) rotate(${p.rotacion})`
</script>

<template>
  <svg
    ref="svg" class="plano" :class="{ escala: modo === 'escala', contorno: modo === 'contorno', editable }" :viewBox="`${vista.x} ${vista.y} ${vista.w} ${vista.h}`"
    :role="interactivo ? 'group' : 'img'" :aria-label="`Plano de ${plano.nombre}`"
    :tabindex="interactivo && !piezas.length ? -1 : undefined"
    :aria-description="interactivo ? 'Flechas para recorrer, Inicio y Fin para ir a los extremos. Enter o espacio para seleccionar.' : undefined"
    @keydown="navegar" @click="clicAccesible"
    @focusin="foco = ($event.target as SVGGElement).dataset.id ?? null" @focusout="foco = null"
    @contextmenu="contexto" :style="{cursor:herramienta?'crosshair':undefined}" @wheel="rueda" @pointerdown="apoyar" @pointermove="mover" @pointerup="soltar" @pointercancel="soltar" @lostpointercapture="soltar"
  >
    <defs>
      <pattern id="grilla-metro" width="1" height="1" patternUnits="userSpaceOnUse">
        <path d="M 1 0 L 0 0 0 1" fill="none" stroke="#d8d4c8" :stroke-width="trazo" />
      </pattern>
      <clipPath :id="idForma"><path :d="caminoForma" clip-rule="evenodd" /></clipPath>
    </defs>
    <path :d="caminoForma" fill="#fff" fill-rule="evenodd" />
    <image
      v-if="urlCroquis && croquis" :href="urlCroquis" :x="plano.croquisX" :y="plano.croquisY"
      :width="croquis.anchoPx * plano.croquisEscala" :height="croquis.altoPx * plano.croquisEscala"
      :opacity="plano.croquisOpacidad" preserveAspectRatio="none" style="pointer-events: none"
    />
    <rect x="0" y="0" :width="plano.ancho" :height="plano.largo" fill="url(#grilla-metro)" :clip-path="`url(#${idForma})`" style="pointer-events: none" />
    <!-- Lo de afuera del depósito (el patio, la escalera) queda atenuado, también el croquis. -->
    <path v-if="conContorno" :d="caminoAfuera" fill="#ebe8df" fill-opacity="0.75" fill-rule="evenodd" style="pointer-events: none" />

    <g v-for="s in documento.sectores" :key="s.id" :data-id="s.id" v-bind="accesibilidad(s.id, 'Sector ' + s.nombre)" :transform="transformar(s)" class="pieza sector" :class="{ elegida: s.id === seleccion, marcada: marcados.has(s.id) }">
      <rect :x="-s.ancho / 2" :y="-s.largo / 2" :width="s.ancho" :height="s.largo" :fill="s.color" fill-opacity="0.12" :stroke="s.color" :stroke-width="trazo * 2" />
      <text :x="-s.ancho / 2 + 0.15" :y="-s.largo / 2 + 0.45" :fill="s.color" font-size="0.4" font-weight="700">{{ s.nombre }}</text>
    </g>

    <g v-for="z in documento.zonas" :key="z.id" :data-id="z.id" v-bind="accesibilidad(z.id, 'Zona ' + z.nombre + ' · ' + z.codigo)" :transform="transformar(z)" class="pieza zona" :class="{ elegida: z.id === seleccion, marcada: marcados.has(z.id) }">
      <rect :x="-z.ancho / 2" :y="-z.largo / 2" :width="z.ancho" :height="z.largo" :fill="ZONAS[z.tipo].color" fill-opacity="0.22"
        :stroke="ZONAS[z.tipo].color" :stroke-width="trazo * 2" :stroke-dasharray="`${trazo * 8} ${trazo * 5}`" />
      <text y="-0.05" text-anchor="middle" font-size="0.32" font-weight="700" :fill="ZONAS[z.tipo].color" :transform="`rotate(${-z.rotacion})`">{{ z.nombre }}</text>
      <text y="0.35" text-anchor="middle" font-size="0.24" fill="#33443e" :transform="`rotate(${-z.rotacion})`">{{ z.codigo }}</text>
    </g>

    <g v-for="e in ordenVisual" :key="e.id" :data-id="e.id" v-bind="accesibilidad(e.id, ficha(e).nombre + ' · ' + codigoEstanteria(e))" :transform="transformar(tamano?.pieza.id === e.id ? tamano.pieza : movimiento?.id === e.id ? { ...e, ...movimiento } : {...e,...movimiento?.grupo?.get(e.id)})" class="pieza estanteria" :class="{ elegida: e.id === seleccion || conjunto?.includes(e.id), marcada: marcados.has(e.id) }">
      <MuebleSvg :pixel-etiqueta="pixelEtiqueta" :ocupacion="ocupacion?.get(e.id)" :pieza="tamano?.pieza.id === e.id ? tamano.pieza : e" :color="colorEstanteria(e)" :trazo="trazo" :nivel="e.id === seleccion ? nivelVisible ?? 1 : 1" />
      <g v-if="fijos?.has(e.id)" pointer-events="none" :transform="'translate('+(-e.ancho*.38)+' 0) scale('+trazo*1.25+')'">
        <title>Bloqueado</title>
        <rect x="-7" y="-3" width="14" height="11" rx="2" fill="#1d2a26"/>
        <path d="M-4 -3 v-3 a4 4 0 0 1 8 0 v3" fill="none" stroke="#1d2a26" stroke-width="2"/>
      </g>
    </g>
    <g v-if="dibujo" pointer-events="none" stroke="#b05a17" :stroke-width="trazo*2">
      <rect v-if="dibujo.tipo==='rectangulo'" :x="Math.min(dibujo.a.x,dibujo.b.x)" :y="Math.min(dibujo.a.y,dibujo.b.y)"
        :width="Math.abs(dibujo.a.x-dibujo.b.x)" :height="Math.abs(dibujo.a.y-dibujo.b.y)" fill="#b05a17" fill-opacity=".12" :stroke-dasharray="trazo*6"/>
      <line v-else :x1="dibujo.a.x" :y1="dibujo.a.y" :x2="dibujo.b.x" :y2="dibujo.b.y"/>
    </g>
    <g v-if="puntos.length" style="pointer-events: none">
      <line v-if="puntos.length === 2" :x1="puntos[0]!.x" :y1="puntos[0]!.y" :x2="puntos[1]!.x" :y2="puntos[1]!.y" stroke="#b05a17" :stroke-width="trazo * 3" />
      <circle v-for="(p, i) in puntos" :key="i" :cx="p.x" :cy="p.y" :r="trazo * 7" fill="#b05a17" stroke="#fff" :stroke-width="trazo * 2" />
    </g>
    <path :d="caminoForma" fill="none" stroke="#1d2a26" :stroke-width="trazo * 2.5" stroke-linejoin="round" style="pointer-events: none" />
    <line v-for="(g,i) in movimiento?.guias" :key="i" :x1="g.a.x" :y1="g.a.y" :x2="g.b.x" :y2="g.b.y" stroke="#00a18d" :stroke-width="trazo * 6" pointer-events="none" />
    <template v-if="mostrarMedidas && !conContorno">
      <text :x="plano.ancho / 2" :y="-0.25" text-anchor="middle" font-size="0.35" fill="#5d6964" style="pointer-events: none">{{ plano.ancho.toLocaleString('es-AR') }} m</text>
      <text :x="-0.25" :y="plano.largo / 2" text-anchor="middle" font-size="0.35" fill="#5d6964" style="pointer-events: none"
        :transform="`rotate(-90 ${-0.25} ${plano.largo / 2})`">{{ plano.largo.toLocaleString('es-AR') }} m</text>
    </template>
    <!-- Con contorno, el largo de cada pared: para compararlo con la cinta. -->
    <g v-else-if="mostrarMedidas" class="paredes" style="pointer-events: none">
      <!-- En píxeles de pantalla, como los trazos: se leen igual con cualquier acercamiento. -->
      <text v-for="p in paredes" :key="p.i" :x="p.medio.x + p.nx * trazo * 13" :y="p.medio.y + p.ny * trazo * 13" text-anchor="middle" dominant-baseline="central"
        :font-size="trazo * (p.corta ? 10 : 12)" :stroke-width="trazo * 3"
        :transform="`rotate(${p.grados} ${p.medio.x + p.nx * trazo * 13} ${p.medio.y + p.ny * trazo * 13})`">{{ p.texto }}</text>
    </g>

    <!-- Lo pegado, antes de aplicarlo. -->
    <path v-if="previa && previa.length > 1" :d="`M ${previa.map((p) => `${p.x} ${p.y}`).join(' L ')} Z`" fill="#e8873a" fill-opacity="0.12"
      stroke="#b05a17" :stroke-width="trazo * 2.5" :stroke-dasharray="`${trazo * 8} ${trazo * 5}`" style="pointer-events: none" />

    <!-- Modo contorno: un círculo por punto (se arrastra) y un + en medio de cada pared (agrega uno). -->
    <g v-if="modo === 'contorno'" class="vertices">
      <g v-for="p in paredes" :key="`l${p.i}`" :data-lado="p.i" class="agregar" :transform="`translate(${p.medio.x} ${p.medio.y})`">
        <circle :r="trazo * 9" fill="#fff" stroke="#b05a17" :stroke-width="trazo * 1.5" />
        <path :d="`M ${-trazo * 4.5} 0 H ${trazo * 4.5} M 0 ${-trazo * 4.5} V ${trazo * 4.5}`" stroke="#b05a17" :stroke-width="trazo * 2" style="pointer-events: none" />
      </g>
      <g v-for="(p, i) in forma" :key="`v${i}`" :data-vertice="i" class="vertice" :class="{ elegido: i === verticeElegido }" :transform="`translate(${p.x} ${p.y})`">
        <circle :r="trazo * (i === verticeElegido ? 11 : 8)" :fill="i === verticeElegido ? '#b05a17' : '#1d2a26'" stroke="#fff" :stroke-width="trazo * 2" />
        <text :y="-trazo * 14" text-anchor="middle" :font-size="trazo * 13" font-weight="700" fill="#1d2a26" style="pointer-events: none">{{ i + 1 }}</text>
      </g>
    </g>
    <ControlesTamano v-if="seleccionada && editable && !fijos?.has(seleccionada.id) && !herramienta && modo === 'normal' && !movimiento"
      :pieza="seleccionada" :pixel="trazo" :fija="tamano?.fija ?? ancla ?? anclaCentral" :previa="tamano" />
    <rect v-if="enfocada && interactivo" class="foco-pieza" :transform="transformar(enfocada)"
      :x="-enfocada.ancho / 2 - 4 * trazo" :y="-altoFoco / 2 - 4 * trazo"
      :width="enfocada.ancho + 8 * trazo" :height="altoFoco + 8 * trazo"
      pointer-events="none" aria-hidden="true" fill="none" stroke="#0059a5"
      stroke-width="3" vector-effect="non-scaling-stroke" />
  </svg>
</template>

<style scoped>
.plano { display: block; width: 100%; height: 100%; background: #ebe8df; touch-action: none; user-select: none; cursor: grab; }
.plano.escala { cursor: crosshair; }
.pieza { cursor: pointer; }
.pieza:focus-visible { outline: none; }
@media (forced-colors: active) { .foco-pieza { stroke: Highlight; } }
.editable .pieza { cursor: move; }
.escala .pieza { cursor: crosshair; }
.pieza text { pointer-events: none; }
/* Con non-scaling-stroke el grosor va en píxeles de pantalla, con cualquier acercamiento. */
.marcada rect { stroke: #c62828; vector-effect: non-scaling-stroke; stroke-width: 2.5px; stroke-dasharray: 6px 4px; }
.elegida rect { stroke: #b05a17; vector-effect: non-scaling-stroke; stroke-width: 4px; stroke-dasharray: none; }
.estanteria.marcada :deep(.huella) { stroke: #c62828; stroke-width: 2.5px; vector-effect: non-scaling-stroke; stroke-dasharray: 6px 4px; }
.estanteria.elegida :deep(.huella) { stroke: #b05a17; vector-effect: non-scaling-stroke; stroke-width: 4px; stroke-dasharray: none; }
.paredes text { fill: #44514c; font-weight: 600; paint-order: stroke; stroke: #ebe8df; }
.contorno .pieza { opacity: .45; pointer-events: none; }
.vertice, .agregar { cursor: pointer; }
.vertice { cursor: move; }
</style>
