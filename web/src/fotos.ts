import { http } from '@/shared/api/httpClient'

/** Las fotos ya pedidas en esta pantalla, por artículo: escanear dos veces lo mismo no vuelve a consultar. */
const porArticulo = new Map<string, Promise<string | null>>()

/** La foto de un artículo de Dux (null si no tiene, o si el emparejado con Tienda Nube es dudoso). Un error no la muestra. */
export function fotoDeArticulo(id: string): Promise<string | null> {
  let foto = porArticulo.get(id)
  if (!foto) {
    foto = http.get<{ url: string | null }>(`/fotos/articulo/${id}`, { timeout: 8000 })
      .then(r => r.data.url ?? null)
      .catch(() => { porArticulo.delete(id); return null })
    porArticulo.set(id, foto)
  }
  return foto
}

/** Las fotos de las líneas de un pedido, por Id de línea. */
export async function fotosDelPedido(id: string): Promise<Record<string, string>> {
  try { return (await http.get<Record<string, string>>(`/fotos/pedido/${id}`, { timeout: 8000 })).data }
  catch { return {} }
}
