<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { accesoDe, asignar, errorAcceso, regionesDe, separada, type AccesoRack } from './acceso'
import { codigoUbicacion, type Estanteria } from './modelo'

const props = defineProps<{ indice:number; pieza: Estanteria; nivel: number; posicion: number }>()
const emit = defineEmits<{ cambiar: [acceso: AccesoRack | null]; seleccionar: [nivel: number, posicion: number] }>()
const acceso = computed(() => accesoDe(props.pieza))
const total = computed(() => props.pieza.profundidad * 100)
const frente = ref('')
const reverso = ref('')
const cm = (v: number) => v.toLocaleString('es-AR', { maximumFractionDigits: 6 })
const numero = (v: string) => v.trim() ? Number(v.replace(',', '.')) : NaN
const a = computed(() => numero(frente.value))
const b = computed(() => numero(reverso.value))
const libre = computed(() => total.value - a.value - b.value)
const actual = computed(()=>props.pieza.distribucion?.tramos?.[props.indice])
const espacios = computed(()=>actual.value?.divisiones?.[props.nivel] ?? props.pieza.posicionesPorNivel)
const cantidad = computed(() => props.posicion || espacios.value === 1 ? 1 : espacios.value)
const filas = computed(() => {
  const regiones = regionesDe(props.pieza)
  return Array.from({ length: cantidad.value }, (_, i) => {
    const posicion = props.indice*100+(props.posicion || i + 1)
    return regiones(props.nivel, posicion).map(r => ({ ...r, codigo: codigoUbicacion(props.pieza, props.nivel, posicion, r.segunda) }))
  })
})
watch([acceso, () => props.indice, () => props.nivel, () => props.posicion, () => props.pieza.id], () => {
  const fondos = acceso.value?.fondos.filter(f => f.nivel === props.nivel && Math.floor(f.posicion/100) === props.indice && (!props.posicion || props.posicion === f.posicion%100)) ?? []
  const f = fondos[0]
  const comun = f && fondos.length === cantidad.value && fondos.every(x => x.frenteCm === f.frenteCm && x.reversoCm === f.reversoCm)
  frente.value = comun ? String(f.frenteCm).replace('.', ',') : ''
  reverso.value = comun ? String(f.reversoCm).replace('.', ',') : ''
}, { immediate: true })
const problema = computed(() => {
  if (!Number.isFinite(libre.value) || a.value < 0 || b.value < 0 || a.value + b.value <= 0)
    return 'Ingresá dos medidas en cm. Usá 0 para dejar una cara sin asignación.'
  const propuesta = asignar(props.pieza, props.nivel, props.posicion, { frenteCm: a.value, reversoCm: b.value }, props.indice)
  return errorAcceso({ ...props.pieza, mueble: { tipo: 'Rack', acceso: propuesta } })
})
function modo(doble: boolean) {
  if (!doble && acceso.value?.fondos.length && !window.confirm('Se quitarán las asignaciones de profundidad y las ubicaciones B independientes. Si contienen stock, el guardado se bloqueará. ¿Continuar?')) return
  emit('cambiar', doble ? { pasilloB: props.pieza.pasillo, fondos: [] } : null)
}
function aplicar(compartir: boolean) {
  if (!compartir && problema.value) return
  emit('cambiar', asignar(props.pieza, props.nivel, props.posicion, compartir ? null : { frenteCm: a.value, reversoCm: b.value }, props.indice))
}
</script>

<template>
  <section class="acceso">
    <h3>Acceso al mobiliario</h3>
    <div class="par">
      <button type="button" :aria-pressed="!acceso" @click="acceso && modo(false)">Acceso simple</button>
      <button type="button" :aria-pressed="!!acceso" @click="!acceso && modo(true)">Doble acceso</button>
    </div>
    <template v-if="acceso">
      <div class="par">
        <span>Cara A · Pasillo {{ pieza.pasillo }}<small>Frente original</small></span>
        <label>Cara B · Pasillo
          <select id="pasillo-b" :value="acceso.pasilloB" @change="emit('cambiar', { ...acceso, pasilloB: Number(($event.target as HTMLSelectElement).value) })">
            <option v-for="p in 99" :key="p" :value="p">{{ p }}</option>
          </select>
        </label>
      </div>
      <small>El código conserva el pasillo A. Las posiciones se numeran desde A.</small>
      <div class="par">
        <label>Nivel
          <select id="acceso-nivel" :value="nivel" @change="emit('seleccionar', Number(($event.target as HTMLSelectElement).value), posicion)">
            <option v-for="n in (actual?.niveles ?? pieza.niveles)" :key="n" :value="n">{{ n }}</option>
          </select>
        </label>
        <label>Aplicar a
          <select id="acceso-espacio" :value="posicion" @change="emit('seleccionar', nivel, Number(($event.target as HTMLSelectElement).value))">
            <option :value="0">Todo el nivel</option>
            <option v-for="p in espacios" :key="p" :value="p">Espacio {{ p }}</option>
          </select>
        </label>
      </div>
      <strong>Fondo útil · {{ cm(total) }} cm</strong>
      <small>Coincide con la profundidad total. Las asignaciones indican espacio reservado, no stock.</small>
      <div class="codigos">
        <div v-for="fila in filas" :key="fila[0]?.codigo">
          <small v-for="r in fila" :key="r.codigo">{{ r.codigo }} · {{ r.cara === 'AB' ? 'Compartida A y B' : 'Cara ' + r.cara }} · {{ cm(r.cm) }} cm</small>
          <small v-if="fila[0]?.cara !== 'AB'">Libre · {{ cm(Math.max(0, total - fila.reduce((s,r) => s + r.cm, 0))) }} cm</small>
        </div>
      </div>
      <div class="par">
        <label>Cara A (cm)<input id="fondo-a" v-model="frente" inputmode="decimal" /></label>
        <label>Cara B (cm)<input id="fondo-b" v-model="reverso" inputmode="decimal" /></label>
      </div>
      <small v-if="problema" :class="{ error: frente && reverso }">{{ problema }}</small>
      <small v-else>Libre · {{ cm(Math.max(0,libre)) }} cm por espacio. {{ separada({ frenteCm:a, reversoCm:b, nivel, posicion }) ? 'Dos códigos por espacio, uno por cara.' : 'Un solo código, acceso exclusivo.' }}</small>
      <button type="button" :disabled="!!problema" @click="aplicar(false)">Aplicar asignación a {{ cantidad }} {{ cantidad === 1 ? 'espacio' : 'espacios' }}</button>
      <button type="button" @click="aplicar(true)">Compartir desde ambas caras</button>
    </template>
  </section>
</template>

<style scoped>
.acceso { grid-column: 1 / -1; display:grid; gap:.55rem; border-block:1px solid #c7d7d4; padding:.75rem 0; font-size:.86rem; }
h3 { margin:0; font-size:.95rem; }
.par { display:grid; grid-template-columns:repeat(2,minmax(0,1fr)); gap:.5rem; align-items:center; }
button, select, input { width:100%; padding:.45rem; border:1px solid #bdcfc9; border-radius:6px; background:white; color:inherit; font:inherit; }
button,select { cursor:pointer; }
button:disabled { opacity:.55; cursor:default; }
button[aria-pressed=true] { background:#006b68; color:white; }
small { display:block; font-size:.8rem; line-height:1.45; }
.error { color:#ac3116; }
.codigos { max-height:7rem; overflow:auto; padding:.45rem; background:#edf6f3; }
</style>
