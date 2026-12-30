<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Button from 'primevue/button'
import Toast from 'primevue/toast'
import { sesion } from './sesion'
import { avisoVersion, recargarAhora } from './version'

const router = useRouter()
const ruta = useRoute()
const navegando = ref(false)
watch(()=>ruta.fullPath,()=>{navegando.value=false})
const persona = computed(() => sesion.estado.persona)
const conMenu = computed(() => persona.value !== null && !persona.value.debeCambiarPassword)
const menu = computed(() => [
  { a: '/', texto: 'Inicio', visible: true },
  { a: '/productos', texto: 'Productos', visible: sesion.puede('productos.ver') },
  { a: '/pedidos', texto: 'Pedidos', visible: sesion.puede('pedidos.ver') },
  { a: '/stock', texto: 'Stock', visible: sesion.puede('stock.ver') },
  { a: '/local', texto: 'Local', visible: sesion.puede('stock.ver') },
  { a: '/deposito', texto: 'Depósito', visible: sesion.puede('deposito.ver') },
  { a: '/dux', texto: 'Dux', visible: sesion.esAdministrador() },
  { a: '/tienda-nube', texto: 'Tienda Nube', visible: sesion.esAdministrador() },
  { a: '/usuarios', texto: 'Usuarios', visible: sesion.esAdministrador() },
  { a: '/auditoria', texto: 'Auditoría', visible: sesion.puede('auditoria.ver') },
].filter((m) => m.visible))

async function salir() {
  await sesion.salir()
  await router.push('/ingresar')
}
</script>

<template>
  <Toast position="bottom-center" />
  <header class="barra" :class="{abierta:navegando}" @keydown.esc="navegando=false">
    <button v-if="conMenu" class="abrir-nav" aria-label="Menú principal" aria-controls="navegacion" :aria-expanded="navegando" @click="navegando=!navegando">
      <i :class="navegando?'pi pi-times':'pi pi-bars'" aria-hidden="true"/>
    </button>
    <RouterLink to="/" class="marca"><img src="/favicon.svg" alt="" width="34" height="34" /><strong>MoroRack</strong></RouterLink>
    <nav id="navegacion" v-if="conMenu" aria-label="Principal" @click="navegando=false">
      <RouterLink v-for="m in menu" :key="m.a" :to="m.a">{{ m.texto }}</RouterLink>
    </nav>
    <div v-if="persona" class="persona">
      <RouterLink v-if="conMenu" to="/mi-password" title="Cambiar mi contraseña">{{ persona.nombre }}</RouterLink>
      <Button label="Salir" size="small" severity="secondary" @click="salir" />
    </div>
  </header>
  <button v-if="navegando" class="cerrar-nav" aria-label="Cerrar navegación" @click="navegando=false"/>
  <div v-if="avisoVersion.visible" class="version-nueva" role="alert" data-prueba="version-nueva">
    <div>
      <strong>Hay una versión nueva o se cortó la conexión</strong>
      <p v-if="avisoVersion.pendiente.length" data-prueba="version-pendiente">No se recargó para no perder {{ avisoVersion.pendiente.join(', ') }}. Terminalo o guardalo y después recargá.</p>
      <p v-else>No se pudo abrir la pantalla. Recargá para seguir.</p>
    </div>
    <Button label="Recargar" icon="pi pi-refresh" size="small" :severity="avisoVersion.pendiente.length ? 'secondary' : undefined" data-prueba="version-recargar" @click="recargarAhora()" />
    <Button v-if="avisoVersion.pendiente.length" label="Seguir acá" size="small" text @click="avisoVersion.visible = false" />
  </div>
  <main :class="{ ancho: ruta.meta.ancho, mapa:ruta.path==='/deposito' }"><RouterView /></main>
</template>
