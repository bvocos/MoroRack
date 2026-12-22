<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import Button from 'primevue/button'
import Message from 'primevue/message'
import Password from 'primevue/password'
import { useToast } from 'primevue/usetoast'
import { mensajeError } from '@/shared/api/httpClient'
import { sesion } from '@/sesion'

const router = useRouter()
const toast = useToast()
const actual = ref('')
const nueva = ref('')
const repetida = ref('')
const error = ref('')
const enviando = ref(false)
const obligatorio = computed(() => sesion.estado.persona?.debeCambiarPassword)

async function guardar() {
  error.value = nueva.value === repetida.value ? '' : 'Las dos contraseñas nuevas no coinciden.'
  if (error.value) return
  enviando.value = true
  try {
    await sesion.cambiarPassword(actual.value, nueva.value)
    toast.add({ severity: 'success', summary: 'Contraseña cambiada', life: 3000 })
    await router.replace('/')
  } catch (e) {
    error.value = mensajeError(e)
  } finally {
    enviando.value = false
  }
}
</script>

<template>
  <form class="formulario angosto" @submit.prevent="guardar">
    <div>
      <h1>Cambiar contraseña</h1>
      <p class="nota" style="margin: 0">{{ obligatorio ? 'La que te dieron es provisoria. Elegí una que sepas sólo vos.' : 'Se cierra tu sesión en los otros equipos.' }}</p>
    </div>
    <div class="campo">
      <label for="actual">Contraseña actual</label>
      <Password v-model="actual" input-id="actual" :feedback="false" toggle-mask fluid :input-props="{ autocomplete: 'current-password', required: true }" />
    </div>
    <div class="campo">
      <label for="nueva">Contraseña nueva</label>
      <Password v-model="nueva" input-id="nueva" :feedback="false" toggle-mask fluid :input-props="{ autocomplete: 'new-password', required: true, minlength: 8 }" />
      <small>8 caracteres o más.</small>
    </div>
    <div class="campo">
      <label for="repetida">Repetí la nueva</label>
      <Password v-model="repetida" input-id="repetida" :feedback="false" toggle-mask fluid :input-props="{ autocomplete: 'new-password', required: true }" />
    </div>
    <Message v-if="error" severity="error">{{ error }}</Message>
    <Button type="submit" label="Guardar contraseña" :loading="enviando" fluid />
  </form>
</template>
