<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref, watch, watchEffect } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Button from 'primevue/button'
import Toast from 'primevue/toast'
import { sesion } from './sesion'
import { avisoVersion, recargarAhora } from './version'
import { ACCESOS_CELULAR, gruposVisibles, guardarPlegado, leerPlegado, seccionActiva } from './menu'
import { algunaPantallaLaOculta, esCelular, esTabletOCelular, tecladoAbierto } from './interfaz'

const router = useRouter()
const ruta = useRoute()
const persona = computed(() => sesion.estado.persona)
const conMenu = computed(() => persona.value !== null && !persona.value.debeCambiarPassword)
const enPlano = computed(() => ruta.path === '/deposito')
/** La barra de arriba de 52 px con «Menú principal»: en tablet y celular, y en el plano también en la computadora (no le quita ancho). */
const conBarra = computed(() => esTabletOCelular.value || enPlano.value)
const conLateral = computed(() => conMenu.value && !conBarra.value)

const grupos = computed(() => (persona.value ? gruposVisibles(sesion) : []))
const secciones = computed(() => grupos.value.flatMap((g) => g.secciones))
const activa = computed(() => seccionActiva(ruta.path, secciones.value))

// Plegado: lo que eligió la persona en este navegador.
const elegido = ref(leerPlegado())
const plegado = computed(() => conLateral.value && elegido.value)
function plegar() {
  elegido.value = !elegido.value
  guardarPlegado(elegido.value)
}

// ——— El menú desplegable (barra de arriba): se cierra con Escape, tocando afuera o eligiendo; el foco vuelve a quien lo abrió. ———
const navegando = ref(false)
let abridor: HTMLElement | null = null
const lateral = ref<HTMLElement | null>(null)
function alternarMenu(e: MouseEvent) {
  if (navegando.value) { cerrarMenu(); return }
  abridor = e.currentTarget as HTMLElement
  navegando.value = true
}
function cerrarMenu() {
  if (!navegando.value) return
  navegando.value = false
  void nextTick(() => {
    const activo = document.activeElement
    // Un campo que se está usando afuera del menú se queda con el foco (por ejemplo, la pistola).
    const enUso = activo instanceof HTMLElement && !lateral.value?.contains(activo) && activo.matches('input, textarea, select, [contenteditable]')
    if (!enUso && abridor?.isConnected) abridor.focus()
  })
}
function alElegir(e: MouseEvent) { if ((e.target as Element).closest('a')) cerrarMenu() }
function cerrarConEscape(e: KeyboardEvent) { if (e.key === 'Escape') cerrarMenu() }
watch(navegando, (abierto) => {
  if (abierto) window.addEventListener('keydown', cerrarConEscape)
  else window.removeEventListener('keydown', cerrarConEscape)
})
watch(() => ruta.fullPath, () => { navegando.value = false })
watch(conBarra, (si) => { if (!si) navegando.value = false })

// ——— Plegado: el nombre aparece al lado, fijo en la pantalla, así el desplazamiento de la lista no lo corta. ———
const nombreMenu = reactive({ visible: false, texto: '', top: 0, left: 0 })
function mostrarNombre(e: Event) {
  if (!plegado.value) return
  const item = (e.target as Element).closest?.('.item')
  if (!(item instanceof HTMLElement)) return
  if (e.type === 'focusin' && !item.matches(':focus-visible')) return
  const r = item.getBoundingClientRect()
  nombreMenu.texto = item.querySelector('.texto')?.textContent?.trim() ?? ''
  nombreMenu.top = Math.min(Math.max(r.top + r.height / 2, 20), window.innerHeight - 20)
  nombreMenu.left = r.right + 8
  nombreMenu.visible = nombreMenu.texto !== ''
}
function ocultarNombre(e: MouseEvent | FocusEvent) {
  const hacia = e.relatedTarget as Node | null
  const item = (e.target as Element).closest?.('.item')
  if (item && hacia && item.contains(hacia)) return
  nombreMenu.visible = false
}
watch(plegado, () => { nombreMenu.visible = false })

// La sección activa queda a la vista dentro de la lista, aunque la lista se desplace.
const lista = ref<HTMLElement | null>(null)
function mostrarActiva() {
  const l = lista.value
  const a = l?.querySelector<HTMLElement>('[aria-current="page"]')
  if (!l || !a) return
  const r = a.getBoundingClientRect(), c = l.getBoundingClientRect()
  if (r.top < c.top) l.scrollTop -= c.top - r.top + 8
  else if (r.bottom > c.bottom) l.scrollTop += r.bottom - c.bottom + 8
}
watch([activa, plegado, conLateral], () => { void nextTick(mostrarActiva) })
onMounted(() => { window.addEventListener('resize', mostrarActiva); void nextTick(mostrarActiva) })
onBeforeUnmount(() => window.removeEventListener('resize', mostrarActiva))

// La barra de abajo del celular: nunca en el plano, con el teclado abierto ni cuando una pantalla la pide oculta (armar un pedido).
const accesos = computed(() => ACCESOS_CELULAR.map((a) => secciones.value.find((s) => s.a === a)).filter((s) => s !== undefined))
const conBarraInferior = computed(() => conMenu.value && esCelular.value && !enPlano.value && !tecladoAbierto.value && !algunaPantallaLaOculta())
const masActiva = computed(() => activa.value !== null && !accesos.value.some((s) => s.a === activa.value))
watchEffect(() => document.body.classList.toggle('con-barra-inferior', conBarraInferior.value))
onBeforeUnmount(() => document.body.classList.remove('con-barra-inferior'))

async function salir() {
  await sesion.salir()
  await router.push('/ingresar')
}
</script>

<template>
  <Toast position="bottom-center" />
  <div class="marco" :class="{ 'con-lateral': conLateral, 'con-barra': conBarra, plegado, 'con-barra-inferior': conBarraInferior }">
    <header v-if="!conLateral" class="barra">
      <button v-if="conMenu" class="abrir-nav" aria-label="Menú principal" aria-controls="navegacion" :aria-expanded="navegando" @click="alternarMenu">
        <i :class="navegando ? 'pi pi-times' : 'pi pi-bars'" aria-hidden="true" />
      </button>
      <RouterLink to="/" class="marca"><img src="/favicon.svg" alt="" width="34" height="34" /><strong>MoroRack</strong></RouterLink>
      <div v-if="persona" class="persona">
        <RouterLink v-if="conMenu" to="/mi-password" title="Cambiar mi contraseña">{{ persona.nombre }}</RouterLink>
        <Button label="Salir" size="small" severity="secondary" @click="salir" />
      </div>
    </header>

    <aside v-if="conMenu" ref="lateral" class="lateral" :class="{ abierta: navegando }"
      @mouseover="mostrarNombre" @mouseout="ocultarNombre" @focusin="mostrarNombre" @focusout="ocultarNombre">
      <div v-if="conLateral" class="lateral-cabeza">
        <RouterLink to="/" class="marca"><img src="/favicon.svg" alt="" width="34" height="34" /><strong>MoroRack</strong></RouterLink>
      </div>
      <nav id="navegacion" ref="lista" aria-label="Principal" @click="alElegir" @scroll.passive="nombreMenu.visible = false">
        <template v-for="(g, i) in grupos" :key="g.titulo">
          <p :id="'grupo-menu-' + i" class="grupo">{{ g.titulo }}</p>
          <ul :aria-labelledby="'grupo-menu-' + i">
            <li v-for="s in g.secciones" :key="s.a">
              <RouterLink :to="s.a" class="item" :class="{ activa: activa === s.a }" :aria-current="activa === s.a ? 'page' : undefined">
                <i :class="s.icono" aria-hidden="true" /><span class="texto">{{ s.texto }}</span>
              </RouterLink>
            </li>
          </ul>
        </template>
      </nav>
      <div v-if="conLateral && persona" class="lateral-pie">
        <RouterLink to="/mi-password" class="item" title="Cambiar mi contraseña" :class="{ activa: ruta.path === '/mi-password' }">
          <i class="pi pi-user" aria-hidden="true" /><span class="texto">{{ persona.nombre }}</span>
        </RouterLink>
        <button type="button" class="item" @click="salir"><i class="pi pi-sign-out" aria-hidden="true" /><span class="texto">Salir</span></button>
        <!-- Con el mouse no se lleva el foco: la pistola sigue escribiendo en su campo. -->
        <button type="button" class="item" data-prueba="plegar-menu" :aria-expanded="!plegado" @mousedown.prevent @click="plegar">
          <i :class="plegado ? 'pi pi-angle-double-right' : 'pi pi-angle-double-left'" aria-hidden="true" />
          <span class="texto">{{ plegado ? 'Desplegar menú' : 'Plegar menú' }}</span>
        </button>
      </div>
    </aside>
    <div v-if="nombreMenu.visible" class="nombre-menu" data-prueba="nombre-menu" aria-hidden="true" :style="{ top: nombreMenu.top + 'px', left: nombreMenu.left + 'px' }">{{ nombreMenu.texto }}</div>
    <button v-if="navegando" class="cerrar-nav" aria-label="Cerrar navegación" @click="cerrarMenu" />

    <div class="columna">
      <div v-if="avisoVersion.visible" class="version-nueva" role="alert" data-prueba="version-nueva">
        <div>
          <strong>Hay una versión nueva o se cortó la conexión</strong>
          <p v-if="avisoVersion.pendiente.length" data-prueba="version-pendiente">No se recargó para no perder {{ avisoVersion.pendiente.join(', ') }}. Terminalo o guardalo y después recargá.</p>
          <p v-else>No se pudo abrir la pantalla. Recargá para seguir.</p>
        </div>
        <Button label="Recargar" icon="pi pi-refresh" size="small" :severity="avisoVersion.pendiente.length ? 'secondary' : undefined" data-prueba="version-recargar" @click="recargarAhora()" />
        <Button v-if="avisoVersion.pendiente.length" label="Seguir acá" size="small" text @click="avisoVersion.visible = false" />
      </div>
      <main :class="{ ancho: ruta.meta.ancho, mapa: enPlano }"><RouterView /></main>
    </div>

    <nav v-if="conBarraInferior" class="barra-inferior" aria-label="Accesos rápidos">
      <RouterLink v-for="s in accesos" :key="s.a" :to="s.a" class="item" :class="{ activa: activa === s.a }" :aria-current="activa === s.a ? 'page' : undefined">
        <i :class="s.icono" aria-hidden="true" /><span>{{ s.texto }}</span>
      </RouterLink>
      <button type="button" class="item" :class="{ activa: masActiva || navegando }" aria-controls="navegacion" :aria-expanded="navegando" @click="alternarMenu">
        <i class="pi pi-ellipsis-h" aria-hidden="true" /><span>Más</span>
      </button>
    </nav>
  </div>
</template>
