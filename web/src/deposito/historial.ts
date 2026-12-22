/**
 * Deshacer y rehacer con copias completas del documento: el plano es chico (miles de números a lo sumo) y así ningún
 * cambio queda a medias.
 */
export class Historial<T> {
  private atras: string[] = []
  private adelante: string[] = []

  constructor(private readonly limite = 100) {}

  /** Antes de cambiar algo: guarda cómo estaba. Un cambio nuevo borra lo que se podía rehacer. */
  registrar(estado: T): void {
    const foto = JSON.stringify(estado)
    if (this.atras.at(-1) === foto) return
    this.atras.push(foto)
    if (this.atras.length > this.limite) this.atras.shift()
    this.adelante = []
  }

  deshacer(actual: T): T | null {
    const anterior = this.atras.pop()
    if (anterior === undefined) return null
    this.adelante.push(JSON.stringify(actual))
    return JSON.parse(anterior) as T
  }

  rehacer(actual: T): T | null {
    const siguiente = this.adelante.pop()
    if (siguiente === undefined) return null
    this.atras.push(JSON.stringify(actual))
    return JSON.parse(siguiente) as T
  }

  /**
   * Corrige todos los estados guardados, para atrás y para adelante, sin perder ninguno. Sirve cuando algo cambió afuera
   * del editor (por ejemplo, una imagen nueva del croquis con su propia escala) y deshacer no tiene que volver a lo viejo.
   */
  ajustarTodos(ajuste: (estado: T) => void): void {
    const corregir = (foto: string) => {
      const estado = JSON.parse(foto) as T
      ajuste(estado)
      return JSON.stringify(estado)
    }
    this.atras = this.atras.map(corregir)
    this.adelante = this.adelante.map(corregir)
  }

  get puedeDeshacer() { return this.atras.length > 0 }
  get puedeRehacer() { return this.adelante.length > 0 }

  limpiar(): void {
    this.atras = []
    this.adelante = []
  }
}
