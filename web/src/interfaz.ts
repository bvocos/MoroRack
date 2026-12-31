import { getCurrentInstance, onBeforeUnmount, reactive, ref } from 'vue'

/** Tamaños de pantalla, los mismos cortes que style.css: computadora (más de 64rem), tablet y celular (hasta 40rem). */
function medida(consulta: string) {
  const lista = typeof window !== 'undefined' && window.matchMedia ? window.matchMedia(consulta) : null
  const coincide = ref(lista?.matches ?? false)
  lista?.addEventListener('change', (e) => { coincide.value = e.matches })
  return coincide
}
export const esTabletOCelular = medida('(max-width: 64rem)')
export const esCelular = medida('(max-width: 40rem)')

// ——— La barra de abajo del celular: una pantalla puede pedir que no aparezca (por ejemplo, mientras se arma un pedido). ———

type Ocultar = () => boolean
const ocultadores = reactive(new Set<Ocultar>())

export function registrarSinBarraInferior(ocultar: Ocultar): () => void {
  ocultadores.add(ocultar)
  return () => { ocultadores.delete(ocultar) }
}

/** Lo mismo, atado a la vida del componente. */
export function usarSinBarraInferior(ocultar: Ocultar) {
  const quitar = registrarSinBarraInferior(ocultar)
  if (getCurrentInstance()) onBeforeUnmount(quitar)
}

export const algunaPantallaLaOculta = () => [...ocultadores].some((o) => o())

// ——— El teclado del celular: el alto visible baja con un campo de texto enfocado. ———

/** Un campo que abre el teclado. Uno con inputmode="none" (sólo pistola) no lo abre. */
export function abreTeclado(el: Element | null): boolean {
  if (!el || typeof el.matches !== 'function') return false
  if (el.getAttribute('inputmode') === 'none' || el.matches(':disabled, [readonly]')) return false
  return el.matches('input:not([type=checkbox],[type=radio],[type=range],[type=button],[type=submit],[type=reset],[type=file],[type=color]), textarea, [contenteditable=""], [contenteditable=true]')
}

/** Lo que tiene que bajar el alto visible para que se considere teclado y no la barra del navegador. */
export const ACHIQUE_TECLADO = 120

/** Decide con el alto visible y el mayor alto visto con ese ancho de pantalla (girar el teléfono lo cambia). */
export function hayTeclado(campoEnfocado: boolean, alto: number, altoCompleto: number): boolean {
  return campoEnfocado && alto < altoCompleto - ACHIQUE_TECLADO
}

export const tecladoAbierto = ref(false)

if (typeof window !== 'undefined') {
  const vista = window.visualViewport
  let ancho = window.innerWidth
  let altoCompleto = vista?.height ?? window.innerHeight
  const revisar = () => {
    const alto = vista?.height ?? window.innerHeight
    if (window.innerWidth !== ancho) { ancho = window.innerWidth; altoCompleto = alto }
    const enfocado = abreTeclado(document.activeElement)
    if (!enfocado || alto > altoCompleto) altoCompleto = Math.max(alto, enfocado ? altoCompleto : 0)
    tecladoAbierto.value = hayTeclado(enfocado, alto, altoCompleto)
  }
  ;(vista ?? window).addEventListener('resize', revisar)
  document.addEventListener('focusin', revisar)
  document.addEventListener('focusout', () => queueMicrotask(revisar))
}
