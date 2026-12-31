<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch, watchEffect } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Button from 'primevue/button'
import Toast from 'primevue/toast'
import { sesion } from './sesion'
import { avisoVersion, recargarAhora } from './version'
import { ACCESOS_CELULAR, gruposVisibles, guardarPlegado, leerPlegado, seccionActiva } from './menu'
import { algunaPantallaLaOculta, esCelular, esTabletOCelular, tecladoAbierto } from './interfaz'

const router = useRouter()
const ruta = useRoute()
const navegando = ref(false)
watch(() => ruta.fullPath, () => { navegando.value = false })
const persona = computed(() => sesion.estado.persona)
const conMenu = computed(() => persona.value !== null && !persona.value.debeCambiarPassword)
const computadora = computed(() => !esTabletOCelular.value)

const grupos = computed(() => (persona.value ? gruposVisibles(sesion) : []))
const secciones = computed(() => grupos.value.flatMap((g) => g.secciones))
const activa = computed(() => seccionActiva(ruta.path, secciones.value))

// Plegado: lo que eligió la persona en este navegador. En el plano arranca plegado sin tocar esa elección.
const elegido = ref(leerPlegado())
const enPlano = computed(() => ruta.path === '/deposito')
const plegadoEnPlano = ref(true)
watch(enPlano, (si) => { if (si) plegadoEnPlano.value = true })
const plegado = computed(() => computadora.value && (enPlano.value ? plegadoEnPlano.value : elegido.value))
function plegar() {
  if (enPlano.value) { plegadoEnPlano.value = !plegadoEnPlano.value; return }
  elegido.value = !elegido.value
  guardarPlegado(elegido.value)
}

// La barra de abajo del celular: nunca en el plano, con el teclado abierto ni cuando una pantalla la pide oculta (armar un pedido).
const accesos = computed(() => ACCESOS_CELULAR.map((a) => secciones.value.find((s) => s.a === a)).filter((s) => s !== undefined))
const conBarraInferior = computed(() => conMenu.value && esCelular.value && !enPlano.value && !tecladoAbierto.value && !algunaPantallaLaOculta())
const masActiva = computed(() => activa.value !== null && !accesos.value.some((s) => s.a === activa.value))
watchEffect(() => document.body.classList.toggle('con-barra-inferior', conBarraInferior.value))
onBeforeUnmount(() => document.body.classList.remove('con-barra-inferior'))

function cerrarConEscape(e: KeyboardEvent) { if (e.key === 'Escape') navegando.value = false }
watch(navegando, (abierto) => {
  if (abierto) window.addEventListener('keydown', cerrarConEscape)
  else window.removeEventListener('keydown', cerrarConEscape)
})

async function salir() {
  await sesion.salir()
  await router.push('/ingresar')
}
</script>

<template>
  <Toast position="bottom-center" />
  <div class="marco" :class="{ 'con-lateral': conMenu && computadora, plegado, 'con-barra-inferior': conBarraInferior }">
    <header v-if="!conMenu || !computadora" class="barra" :class="{ abierta: navegando }">
      <button v-if="conMenu" class="abrir-nav" aria-label="Menú principal" aria-controls="navegacion" :aria-expanded="navegando" @click="navegando = !navegando">
        <i :class="navegando ? 'pi pi-times' : 'pi pi-bars'" aria-hidden="true" />
      </button>
      <RouterLink to="/" class="marca"><img src="/favicon.svg" alt="" width="34" height="34" /><strong>MoroRack</strong></RouterLink>
      <div v-if="persona" class="persona">
        <RouterLink v-if="conMenu" to="/mi-password" title="Cambiar mi contraseña">{{ persona.nombre }}</RouterLink>
        <Button label="Salir" size="small" severity="secondary" @click="salir" />
      </div>
    </header>

    <aside v-if="conMenu" class="lateral" :class="{ abierta: navegando }">
      <div v-if="computadora" class="lateral-cabeza">
        <RouterLink to="/" class="marca"><img src="/favicon.svg" alt="" width="34" height="34" /><strong>MoroRack</strong></RouterLink>
      </div>
      <nav id="navegacion" aria-label="Principal" @click="navegando = false">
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
      <div v-if="computadora && persona" class="lateral-pie">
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
    <button v-if="navegando" class="cerrar-nav" aria-label="Cerrar navegación" @click="navegando = false" />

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
      <button type="button" class="item" :class="{ activa: masActiva || navegando }" aria-controls="navegacion" :aria-expanded="navegando" @click="navegando = !navegando">
        <i class="pi pi-ellipsis-h" aria-hidden="true" /><span>Más</span>
      </button>
    </nav>
  </div>
</template>
