<script setup lang="ts">
import { computed } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Button from 'primevue/button'
import Toast from 'primevue/toast'
import { sesion } from './sesion'

const router = useRouter()
const ruta = useRoute()
const persona = computed(() => sesion.estado.persona)
const conMenu = computed(() => persona.value !== null && !persona.value.debeCambiarPassword)
const menu = computed(() => [
  { a: '/', texto: 'Inicio', visible: true },
  { a: '/productos', texto: 'Productos', visible: sesion.puede('productos.ver') },
  { a: '/pedidos', texto: 'Pedidos', visible: sesion.puede('pedidos.ver') },
  { a: '/stock', texto: 'Stock', visible: sesion.puede('stock.ver') },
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
  <header class="barra">
    <RouterLink to="/" class="marca"><img src="/favicon.svg" alt="" width="34" height="34" /><strong>MoroRack</strong></RouterLink>
    <nav v-if="conMenu" aria-label="Principal">
      <RouterLink v-for="m in menu" :key="m.a" :to="m.a">{{ m.texto }}</RouterLink>
    </nav>
    <div v-if="persona" class="persona">
      <RouterLink v-if="conMenu" to="/mi-password" title="Cambiar mi contraseña">{{ persona.nombre }}</RouterLink>
      <Button label="Salir" size="small" severity="secondary" @click="salir" />
    </div>
  </header>
  <main :class="{ ancho: ruta.meta.ancho }"><RouterView /></main>
</template>
