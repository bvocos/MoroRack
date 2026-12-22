<script setup lang="ts">
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { codigoEstanteria, ZONAS, type Croquis, type Documento, type Estanteria, type Punto } from './modelo'

/**
 * El plano dibujado en SVG, en metros. Sirve para ver y para editar: arrastra piezas, desplaza y acerca (rueda, mouse o
 * dos dedos) y avisa los toques. No cambia el documento: lo hace quien lo usa, con lo que este componente emite.
 */
const props = withDefaults(defineProps<{
  documento: Documento
  croquis?: Croquis | null
  seleccion?: string | null
  editable?: boolean
  /** Piezas con algún aviso: se marcan en rojo. */
  marcados?: string[]
  /** «escala»: cada toque marca un punto en lugar de elegir. */
  modo?: 'normal' | 'escala'
  puntos?: Punto[]
}>(), { croquis: null, seleccion: null, editable: false, marcados: () => [], modo: 'normal', puntos: () => [] })

const emit = defineEmits<{
  seleccionar: [id: string | null]
  arrastreInicio: [id: string]
  arrastre: [id: string, dx: number, dy: number]
  arrastreFin: [id: string, movido: boolean]
  punto: [p: Punto]
}>()

const svg = ref<SVGSVGElement | null>(null)
const vista = reactive({ x: -1, y: -1, w: 12, h: 8 })
const marcados = computed(() => new Set(props.marcados))
const sectores = computed(() => new Map(props.documento.sectores.map((s) => [s.id, s])))
const plano = computed(() => props.documento.plano)
const urlCroquis = computed(() => props.croquis ? `/api/deposito/croquis?h=${props.croquis.huella}` : null)

/** Grosor de línea que se ve igual con cualquier acercamiento. */
const trazo = computed(() => {
  const ancho = svg.value?.clientWidth || 800
  return vista.w / ancho
})

function encuadrar() {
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
  Object.assign(vista, { x: p.x - vista.w / 2, y: p.y - vista.h / 2 })
}

defineExpose({ encuadrar, centro, mostrar })
onMounted(encuadrar)
watch(() => [plano.value.ancho, plano.value.largo], encuadrar)

function aMetros(e: { clientX: number; clientY: number }): Punto {
  const matriz = svg.value?.getScreenCTM()
  if (!matriz) return { x: 0, y: 0 }
  const p = new DOMPoint(e.clientX, e.clientY).matrixTransform(matriz.inverse())
  return { x: p.x, y: p.y }
}

function acercar(factor: number, foco: Punto) {
  const w = Math.min(Math.max(vista.w * factor, 1), 2000)
  const real = w / vista.w
  Object.assign(vista, { x: foco.x - (foco.x - vista.x) * real, y: foco.y - (foco.y - vista.y) * real, w, h: vista.h * real })
}

function rueda(e: WheelEvent) {
  e.preventDefault()
  acercar(Math.exp(e.deltaY * 0.0015), aMetros(e))
}

// Punteros apoyados: uno arrastra o desplaza, dos acercan.
const punteros = new Map<number, { x: number; y: number }>()
let gesto: { tipo: 'pieza'; id: string; inicio: Punto; movido: boolean } | { tipo: 'vista'; inicio: { x: number; y: number }; vista: { x: number; y: number }; recorrido: number; sobrePieza: boolean } | { tipo: 'pellizco'; distancia: number } | null = null

function apoyar(e: PointerEvent) {
  if (e.button !== 0 && e.pointerType === 'mouse') return
  svg.value?.setPointerCapture(e.pointerId)
  punteros.set(e.pointerId, { x: e.clientX, y: e.clientY })
  if (punteros.size === 2) {
    const [a, b] = [...punteros.values()]
    if (gesto?.tipo === 'pieza') emit('arrastreFin', gesto.id, gesto.movido)
    gesto = { tipo: 'pellizco', distancia: Math.hypot(a!.x - b!.x, a!.y - b!.y) }
    return
  }
  const id = (e.target as Element).closest('[data-id]')?.getAttribute('data-id')
  if (props.modo === 'normal' && id) {
    emit('seleccionar', id)
    if (props.editable) {
      gesto = { tipo: 'pieza', id, inicio: aMetros(e), movido: false }
      emit('arrastreInicio', id)
      return
    }
  }
  // Sin editar, una pieza también desplaza la vista; un toque corto la deja elegida.
  gesto = { tipo: 'vista', inicio: { x: e.clientX, y: e.clientY }, vista: { x: vista.x, y: vista.y }, recorrido: 0, sobrePieza: props.modo === 'normal' && !!id }
}

function mover(e: PointerEvent) {
  if (!punteros.has(e.pointerId)) return
  punteros.set(e.pointerId, { x: e.clientX, y: e.clientY })
  if (gesto?.tipo === 'pellizco' && punteros.size === 2) {
    const [a, b] = [...punteros.values()]
    const distancia = Math.hypot(a!.x - b!.x, a!.y - b!.y)
    if (distancia > 0) acercar(gesto.distancia / distancia, aMetros({ clientX: (a!.x + b!.x) / 2, clientY: (a!.y + b!.y) / 2 }))
    gesto.distancia = distancia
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
    Object.assign(vista, { x: gesto.vista.x - dx * escala, y: gesto.vista.y - dy * escala })
  }
}

function soltar(e: PointerEvent) {
  if (!punteros.delete(e.pointerId)) return
  if (gesto?.tipo === 'pieza') emit('arrastreFin', gesto.id, gesto.movido)
  // Un toque sin desplazar: en modo escala marca el punto; si no, suelta la selección.
  if (gesto?.tipo === 'vista' && gesto.recorrido < 6) {
    if (props.modo === 'escala') emit('punto', aMetros(e))
    else if (!gesto.sobrePieza) emit('seleccionar', null)
  }
  gesto = null
}

const colorEstanteria = (e: Estanteria) => (e.sectorId && sectores.value.get(e.sectorId)?.color) || '#78909c'
const transformar = (p: { x: number; y: number; rotacion: number }) => `translate(${p.x} ${p.y}) rotate(${p.rotacion})`
</script>

<template>
  <svg
    ref="svg" class="plano" :class="{ escala: modo === 'escala', editable }" :viewBox="`${vista.x} ${vista.y} ${vista.w} ${vista.h}`"
    role="img" :aria-label="`Plano de ${plano.nombre}`"
    @wheel="rueda" @pointerdown="apoyar" @pointermove="mover" @pointerup="soltar" @pointercancel="soltar"
  >
    <defs>
      <pattern id="grilla-metro" width="1" height="1" patternUnits="userSpaceOnUse">
        <path d="M 1 0 L 0 0 0 1" fill="none" stroke="#d8d4c8" :stroke-width="trazo" />
      </pattern>
    </defs>
    <rect x="0" y="0" :width="plano.ancho" :height="plano.largo" fill="#fff" />
    <image
      v-if="urlCroquis && croquis" :href="urlCroquis" :x="plano.croquisX" :y="plano.croquisY"
      :width="croquis.anchoPx * plano.croquisEscala" :height="croquis.altoPx * plano.croquisEscala"
      :opacity="plano.croquisOpacidad" preserveAspectRatio="none" style="pointer-events: none"
    />
    <rect x="0" y="0" :width="plano.ancho" :height="plano.largo" fill="url(#grilla-metro)" style="pointer-events: none" />

    <g v-for="s in documento.sectores" :key="s.id" :data-id="s.id" :transform="transformar(s)" class="pieza sector" :class="{ elegida: s.id === seleccion, marcada: marcados.has(s.id) }">
      <rect :x="-s.ancho / 2" :y="-s.largo / 2" :width="s.ancho" :height="s.largo" :fill="s.color" fill-opacity="0.12" :stroke="s.color" :stroke-width="trazo * 2" />
      <text :x="-s.ancho / 2 + 0.15" :y="-s.largo / 2 + 0.45" :fill="s.color" font-size="0.4" font-weight="700">{{ s.nombre }}</text>
    </g>

    <g v-for="z in documento.zonas" :key="z.id" :data-id="z.id" :transform="transformar(z)" class="pieza zona" :class="{ elegida: z.id === seleccion, marcada: marcados.has(z.id) }">
      <rect :x="-z.ancho / 2" :y="-z.largo / 2" :width="z.ancho" :height="z.largo" :fill="ZONAS[z.tipo].color" fill-opacity="0.22"
        :stroke="ZONAS[z.tipo].color" :stroke-width="trazo * 2" :stroke-dasharray="`${trazo * 8} ${trazo * 5}`" />
      <text y="-0.05" text-anchor="middle" font-size="0.32" font-weight="700" :fill="ZONAS[z.tipo].color" :transform="`rotate(${-z.rotacion})`">{{ z.nombre }}</text>
      <text y="0.35" text-anchor="middle" font-size="0.24" fill="#33443e" :transform="`rotate(${-z.rotacion})`">{{ z.codigo }}</text>
    </g>

    <g v-for="e in documento.estanterias" :key="e.id" :data-id="e.id" :transform="transformar(e)" class="pieza estanteria" :class="{ elegida: e.id === seleccion, marcada: marcados.has(e.id) }">
      <rect :x="-e.ancho / 2" :y="-e.profundidad / 2" :width="e.ancho" :height="e.profundidad" :fill="colorEstanteria(e)" fill-opacity="0.55"
        stroke="#1d2a26" :stroke-width="trazo * 1.5" />
      <!-- El frente: por donde se toma la mercadería. -->
      <line :x1="-e.ancho / 2" :y1="e.profundidad / 2" :x2="e.ancho / 2" :y2="e.profundidad / 2" stroke="#1d2a26" :stroke-width="trazo * 4" />
      <text text-anchor="middle" dominant-baseline="central" :font-size="Math.min(0.28, e.ancho / 5.5)" font-weight="700" fill="#1d2a26"
        :transform="`rotate(${-e.rotacion})`">{{ codigoEstanteria(e) }}</text>
    </g>

    <g v-if="puntos.length" style="pointer-events: none">
      <line v-if="puntos.length === 2" :x1="puntos[0]!.x" :y1="puntos[0]!.y" :x2="puntos[1]!.x" :y2="puntos[1]!.y" stroke="#b05a17" :stroke-width="trazo * 3" />
      <circle v-for="(p, i) in puntos" :key="i" :cx="p.x" :cy="p.y" :r="trazo * 7" fill="#b05a17" stroke="#fff" :stroke-width="trazo * 2" />
    </g>
    <rect x="0" y="0" :width="plano.ancho" :height="plano.largo" fill="none" stroke="#1d2a26" :stroke-width="trazo * 2.5" style="pointer-events: none" />
    <text :x="plano.ancho / 2" :y="-0.25" text-anchor="middle" font-size="0.35" fill="#5d6964" style="pointer-events: none">{{ plano.ancho.toLocaleString('es-AR') }} m</text>
    <text :x="-0.25" :y="plano.largo / 2" text-anchor="middle" font-size="0.35" fill="#5d6964" style="pointer-events: none"
      :transform="`rotate(-90 ${-0.25} ${plano.largo / 2})`">{{ plano.largo.toLocaleString('es-AR') }} m</text>
  </svg>
</template>

<style scoped>
.plano { display: block; width: 100%; height: 100%; background: #ebe8df; touch-action: none; user-select: none; cursor: grab; }
.plano.escala { cursor: crosshair; }
.pieza { cursor: pointer; }
.editable .pieza { cursor: move; }
.escala .pieza { cursor: crosshair; }
.pieza text { pointer-events: none; }
/* Con non-scaling-stroke el grosor va en píxeles de pantalla, con cualquier acercamiento. */
.marcada rect { stroke: #c62828; vector-effect: non-scaling-stroke; stroke-width: 2.5px; stroke-dasharray: 6px 4px; }
.elegida rect { stroke: #b05a17; vector-effect: non-scaling-stroke; stroke-width: 4px; stroke-dasharray: none; }
.estanteria.elegida rect { fill: #f4c9a4; fill-opacity: .95; }
</style>
