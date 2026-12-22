<script setup lang="ts">
import { ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Button from 'primevue/button'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import Password from 'primevue/password'
import { mensajeError } from '@/shared/api/httpClient'
import { sesion } from '@/sesion'

const router = useRouter()
const usuario = ref('')
const password = ref('')
const error = ref('')
const vencida = ref(useRoute().query.vencida !== undefined)
const enviando = ref(false)

async function entrar() {
  enviando.value = true
  error.value = ''
  vencida.value = false
  try {
    await sesion.entrar(usuario.value, password.value)
    await router.replace('/')
  } catch (e) {
    error.value = mensajeError(e)
  } finally {
    enviando.value = false
  }
}
</script>

<template>
  <form class="formulario angosto" @submit.prevent="entrar">
    <div>
      <h1>Ingresar</h1>
      <p class="nota" style="margin: 0">Cada cosa en su rack.</p>
    </div>
    <div class="campo">
      <label for="usuario">Usuario</label>
      <InputText id="usuario" v-model="usuario" autocomplete="username" autocapitalize="none" required fluid autofocus />
    </div>
    <div class="campo">
      <label for="password">Contraseña</label>
      <Password v-model="password" input-id="password" :feedback="false" toggle-mask fluid :input-props="{ autocomplete: 'current-password', required: true }" />
    </div>
    <Message v-if="vencida" severity="info">Tu sesión se cerró. Volvé a ingresar.</Message>
    <Message v-if="error" severity="error">{{ error }}</Message>
    <Button type="submit" label="Ingresar" :loading="enviando" fluid />
  </form>
</template>
