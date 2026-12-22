<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import Button from 'primevue/button'
import Checkbox from 'primevue/checkbox'
import Dialog from 'primevue/dialog'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import Select from 'primevue/select'
import Tag from 'primevue/tag'
import ToggleSwitch from 'primevue/toggleswitch'
import { useToast } from 'primevue/usetoast'
import { http, mensajeError } from '@/shared/api/httpClient'
import { ADMINISTRADOR, sesion } from '@/sesion'
import { ajustesDesde, permisosEfectivos, type Opciones, type Usuario } from '@/usuarios'

const toast = useToast()
const usuarios = ref<Usuario[]>([])
const opciones = ref<Opciones>({ perfiles: [], modulos: [] })
const cargando = ref(true)
const errorCarga = ref('')

const abierto = ref(false)
const editado = ref<Usuario | null>(null)
const guardando = ref(false)
const error = ref('')
const f = reactive({ nombre: '', nombreUsuario: '', password: '', perfil: '', activo: true, permisos: [] as string[] })

const perfil = computed(() => opciones.value.perfiles.find((p) => p.clave === f.perfil))
const esPropio = computed(() => editado.value?.id === sesion.estado.persona?.id)
const nombrePerfil = (clave: string) => opciones.value.perfiles.find((p) => p.clave === clave)?.nombre ?? clave

async function cargar() {
  try {
    const [lista, o] = await Promise.all([http.get<Usuario[]>('/usuarios'), http.get<Opciones>('/usuarios/opciones')])
    usuarios.value = lista.data
    opciones.value = o.data
  } catch (e) {
    errorCarga.value = mensajeError(e)
  } finally {
    cargando.value = false
  }
}
onMounted(cargar)

function abrir(u: Usuario | null) {
  editado.value = u
  error.value = ''
  Object.assign(f, { nombre: u?.nombre ?? '', nombreUsuario: u?.nombreUsuario ?? '', password: '', perfil: u?.perfil ?? '', activo: u?.activo ?? true })
  f.permisos = permisosEfectivos(perfil.value?.permisos ?? [], u?.ajustes ?? {})
  abierto.value = true
}

function alCambiarPerfil() {
  f.permisos = [...(perfil.value?.permisos ?? [])]
}

async function guardar() {
  guardando.value = true
  error.value = ''
  const datos = {
    nombre: f.nombre, nombreUsuario: f.nombreUsuario, password: f.password || null, perfil: f.perfil, activo: f.activo,
    ajustes: ajustesDesde(perfil.value?.permisos ?? [], f.permisos),
  }
  try {
    if (editado.value) await http.put(`/usuarios/${editado.value.id}`, datos)
    else await http.post('/usuarios', datos)
    abierto.value = false
    toast.add({ severity: 'success', summary: editado.value ? 'Cambios guardados' : 'Usuario creado', life: 3000 })
    // Si me cambié la contraseña desde acá, la sesión se cerró: la próxima consulta lleva al ingreso.
    if (esPropio.value) await sesion.revisar()
    await cargar()
  } catch (e) {
    error.value = mensajeError(e)
  } finally {
    guardando.value = false
  }
}
</script>

<template>
  <div class="encabezado">
    <div>
      <h1>Usuarios</h1>
      <p class="nota">Cada persona entra con su propio usuario, así queda registrado quién hizo cada cosa.</p>
    </div>
    <Button label="Nuevo usuario" icon="pi pi-plus" :disabled="cargando" @click="abrir(null)" />
  </div>
  <p v-if="cargando" class="nota">Cargando…</p>
  <Message v-else-if="errorCarga" severity="error">{{ errorCarga }}</Message>
  <ul v-else class="lista">
    <li v-for="u in usuarios" :key="u.id" :class="{ inactivo: !u.activo }">
      <div>
        <strong>{{ u.nombre }}</strong>
        <span>{{ u.nombreUsuario }}</span>
      </div>
      <div class="datos">
        {{ nombrePerfil(u.perfil) }}<template v-if="Object.keys(u.ajustes).length"> (con ajustes)</template>
        <Tag v-if="!u.activo" severity="secondary" value="Inactivo" />
        <Tag v-else-if="u.bloqueado" severity="danger" value="Bloqueado por intentos" />
        <Tag v-else-if="u.debeCambiarPassword" severity="warn" value="Falta que elija su contraseña" />
      </div>
      <Button label="Editar" severity="secondary" size="small" :aria-label="`Editar a ${u.nombre}`" @click="abrir(u)" />
    </li>
  </ul>

  <Dialog v-model:visible="abierto" modal :header="editado ? `Editar a ${editado.nombre}` : 'Nuevo usuario'" :style="{ width: '32rem', maxWidth: '94vw' }">
    <form id="form-usuario" class="formulario" style="padding-bottom: 1rem" autocomplete="off" @submit.prevent="guardar">
      <div class="campo">
        <label for="u-nombre">Nombre</label>
        <InputText id="u-nombre" v-model="f.nombre" required maxlength="100" fluid />
      </div>
      <div class="campo">
        <label for="u-usuario">Usuario para ingresar</label>
        <InputText id="u-usuario" v-model="f.nombreUsuario" required minlength="3" maxlength="50" autocapitalize="none" autocomplete="off" fluid />
      </div>
      <div class="campo">
        <label for="u-password">{{ editado ? 'Nueva contraseña provisoria' : 'Contraseña provisoria' }}</label>
        <InputText id="u-password" v-model="f.password" :required="!editado" minlength="8" autocapitalize="none" autocomplete="off" fluid />
        <small>{{ editado ? 'Dejala vacía para no cambiarla.' : '8 caracteres o más.' }} Al entrar va a tener que elegir una propia.</small>
      </div>
      <div class="campo">
        <label for="u-perfil">Perfil</label>
        <Select v-model="f.perfil" label-id="u-perfil" :options="opciones.perfiles" option-label="nombre" option-value="clave" placeholder="Elegí un perfil" :disabled="esPropio" fluid @change="alCambiarPerfil" />
        <small v-if="perfil">{{ perfil.descripcion }}</small>
      </div>
      <fieldset v-if="perfil && f.perfil !== ADMINISTRADOR">
        <legend>Permisos</legend>
        <p class="nota">Vienen del perfil y podés ajustarlos para esta persona. A medida que se sumen módulos, van a aparecer acá.</p>
        <div v-for="m in opciones.modulos" :key="m.clave">
          <strong>{{ m.nombre }}</strong>
          <label v-for="a in m.acciones" :key="a.permiso" class="permiso"><Checkbox v-model="f.permisos" :value="a.permiso" /> {{ a.nombre }}</label>
        </div>
      </fieldset>
      <label v-if="editado && !esPropio" class="permiso"><ToggleSwitch v-model="f.activo" /> {{ f.activo ? 'Activo: puede ingresar' : 'Inactivo: no puede ingresar' }}</label>
      <Message v-if="error" severity="error">{{ error }}</Message>
    </form>
    <template #footer>
      <Button label="Cancelar" severity="secondary" text @click="abierto = false" />
      <Button type="submit" form="form-usuario" label="Guardar" :loading="guardando" />
    </template>
  </Dialog>
</template>

<style scoped>
.lista { list-style: none; margin: 0; padding: 0; border-top: 1px solid var(--linea); }
.lista li { display: grid; grid-template-columns: 1fr 1fr auto; gap: .5rem 1rem; align-items: center; padding: .85rem 0; border-bottom: 1px solid var(--linea); }
.lista span { color: var(--suave); }
.lista li > div:first-child { display: grid; }
.datos { display: flex; flex-wrap: wrap; align-items: center; gap: .25rem .6rem; }
.inactivo strong { color: var(--suave); }
fieldset { border: 1px solid var(--linea); border-radius: 8px; padding: .75rem 1rem 1rem; margin: 0; }
legend { font-weight: 600; font-size: .93rem; padding: 0 .35rem; }
fieldset .nota { font-size: .9rem; margin-bottom: .75rem; }
.permiso { display: flex; align-items: center; gap: .6rem; min-height: 2.5rem; cursor: pointer; }
@media (max-width: 40rem) {
  .lista li { grid-template-columns: 1fr auto; }
  .datos { grid-column: 1; grid-row: 2; }
  .lista li > button { grid-row: 1 / 3; grid-column: 2; }
}
</style>
