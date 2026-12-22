import axios, { AxiosError } from 'axios'

export const http = axios.create({ baseURL: '/api', withCredentials: true, timeout: 20000 })

/** El mensaje de la API listo para mostrar: los errores por campo, el detalle o el título. */
export function mensajeError(error: unknown): string {
  const respuesta = error instanceof AxiosError ? error.response : undefined
  if (!respuesta) return 'No se pudo conectar con el sistema. Revisá la conexión y probá de nuevo.'
  // 502: falló Dux, y la API explica qué pasó.
  if (respuesta.status >= 500 && !(respuesta.status === 502 && respuesta.data?.title)) return 'El sistema tuvo un problema. Probá de nuevo en unos segundos.'
  if (respuesta.status === 403 && !respuesta.data?.title) return 'No tenés permiso para hacer esto.'
  const datos = respuesta.data ?? {}
  if (datos.errors) return Object.values(datos.errors as Record<string, string[]>).flat().join(' ')
  if (respuesta.status === 429 && !datos.title) return 'Demasiados intentos. Esperá unos minutos.'
  return [datos.title, datos.detail].filter(Boolean).join(' ') || 'No se pudo completar la operación.'
}

let saliendo = false
http.interceptors.response.use(undefined, (error: AxiosError) => {
  const ruta = error.config?.url ?? ''
  // La sesión venció o la cerró un administrador: de vuelta al ingreso.
  if (error.response?.status === 401 && !ruta.startsWith('/sesion') && !saliendo) {
    saliendo = true
    window.location.assign('/ingresar?vencida=1')
  }
  return Promise.reject(error)
})
