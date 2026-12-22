/**
 * Prepara el croquis antes de subirlo. Una foto de celular suele venir «acostada» con una marca EXIF que dice cómo
 * girarla: el navegador la muestra derecha, pero sus medidas son las de antes de girar, y la escala quedaría distinta
 * en cada eje. Acá se dibuja ya girada en un lienzo, con el lado mayor limitado, y se vuelve a exportar: sale derecha,
 * más liviana y sin los datos que traía la foto (GPS incluido).
 */

export const LADO_MAXIMO = 4000
export const MAXIMO_BYTES = 10 * 1024 * 1024
/** Lo que se acepta del disco antes de procesar: una foto grande de celular pesa 5 a 15 MB. */
export const MAXIMO_ORIGINAL = 50 * 1024 * 1024

export function medidasLimitadas(ancho: number, alto: number, maximo = LADO_MAXIMO): { ancho: number; alto: number } {
  const mayor = Math.max(ancho, alto)
  if (mayor <= maximo) return { ancho, alto }
  const factor = maximo / mayor
  return { ancho: Math.max(1, Math.round(ancho * factor)), alto: Math.max(1, Math.round(alto * factor)) }
}

/** Un plano dibujado (PNG) conserva los bordes nítidos; una foto va como JPG. */
export function tipoDeSalida(tipoOriginal: string): 'image/png' | 'image/jpeg' | 'image/webp' {
  if (tipoOriginal === 'image/png') return 'image/png'
  if (tipoOriginal === 'image/webp') return 'image/webp'
  return 'image/jpeg'
}

function exportar(lienzo: HTMLCanvasElement, tipo: string, calidad: number): Promise<Blob> {
  return new Promise((listo, falla) => lienzo.toBlob((b) => (b ? listo(b) : falla(new Error('No se pudo preparar la imagen.'))), tipo, calidad))
}

/** La imagen derecha y lista para subir. Si como PNG pasa de 10 MB, prueba como JPG. */
export async function enderezar(archivo: Blob): Promise<Blob> {
  let mapa: ImageBitmap
  try {
    mapa = await createImageBitmap(archivo, { imageOrientation: 'from-image' })
  } catch {
    throw new Error('El archivo no es una imagen que el navegador pueda abrir. Usá PNG, JPG o WebP.')
  }
  try {
    const { ancho, alto } = medidasLimitadas(mapa.width, mapa.height)
    const lienzo = document.createElement('canvas')
    lienzo.width = ancho
    lienzo.height = alto
    const ctx = lienzo.getContext('2d')
    if (!ctx) throw new Error('El navegador no pudo preparar la imagen.')
    const tipo = tipoDeSalida(archivo.type)
    // El JPG no tiene transparencia: fondo blanco, como el papel.
    if (tipo === 'image/jpeg') { ctx.fillStyle = '#fff'; ctx.fillRect(0, 0, ancho, alto) }
    ctx.drawImage(mapa, 0, 0, ancho, alto)
    let blob = await exportar(lienzo, tipo, 0.9)
    for (const calidad of [0.85, 0.7]) {
      if (blob.size <= MAXIMO_BYTES) break
      blob = await exportar(lienzo, 'image/jpeg', calidad)
    }
    lienzo.width = lienzo.height = 0
    return blob
  } finally {
    mapa.close()
  }
}
