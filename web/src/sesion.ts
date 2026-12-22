import { reactive } from 'vue'
import { http } from '@/shared/api/httpClient'

export interface Persona {
  id: string
  nombre: string
  usuario: string
  perfil: string
  permisos: string[]
  debeCambiarPassword: boolean
}

export const ADMINISTRADOR = 'administrador'

const estado = reactive<{ persona: Persona | null; revisada: boolean }>({ persona: null, revisada: false })

export const sesion = {
  estado,
  async revisar() {
    try {
      estado.persona = (await http.get<Persona>('/sesion')).data
    } catch {
      estado.persona = null
    }
    estado.revisada = true
  },
  async entrar(usuario: string, password: string) {
    estado.persona = (await http.post<Persona>('/sesion/entrar', { usuario, password })).data
  },
  async cambiarPassword(passwordActual: string, passwordNueva: string) {
    estado.persona = (await http.post<Persona>('/sesion/password', { passwordActual, passwordNueva })).data
  },
  async salir() {
    await http.post('/sesion/salir')
    estado.persona = null
  },
  esAdministrador: () => estado.persona?.perfil === ADMINISTRADOR,
  puede: (permiso: string) => estado.persona?.permisos.includes(permiso) === true,
}
