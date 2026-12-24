import { espaciosUtiles, type Contenedor } from './contenedores'
import { accesoDe, regionesDe } from './acceso'
import type { Estanteria } from './modelo'
import { avisosDe, tramosDe, type Rack } from './modulosRack'
export function medidaPositiva(texto: string) {
  const s = texto.trim().replace(',', '.')
  const valor = Number(s)
  return /^[+]?(?:\d+\.?\d*|\.\d+)(?:e[+-]?\d+)?$/i.test(s) && Number.isFinite(valor) && valor > 0 ? valor : null
}

// Evitar perder una caja cuando la división exacta cae apenas por debajo de un entero.
type Caja = {ancho:number; fondo:number; alto:number}
export function unidadesEn(espacio:Caja, frente:number, profundidad:number|null, alto:number|null, giro:boolean, capas:number) {
  const normal=enteras(espacio.ancho,frente)*(profundidad?enteras(espacio.fondo,profundidad):1)
  const girada=giro&&profundidad?enteras(espacio.ancho,profundidad)*enteras(espacio.fondo,frente):0
  return Math.max(normal,girada)*(alto?Math.min(capas,enteras(espacio.alto,alto)):1)
}

function enteras(disponible: number, medida: number) {
  const n = disponible / medida
  return Math.floor(n + n * Number.EPSILON * 2)
}

interface Estimacion {
  contenedores?: boolean
  restringida?: boolean
  error?: string
  anchoPosicion?: number
  porCara?: { cara: string; cantidad: number }[]
  resultado?: { porFila: number; filas: number; posicion: number; nivel: number; total: number }
}

export function capacidad(e: Rack & Pick<Estanteria, 'profundidad' | 'mueble'>, ancho: string, fondo: string, altura = '', nivel = 1, posicion = 1, indice = 0, lista:Contenedor[] = [], giro = false, capas = 1): Estimacion {
  const moviles=lista.filter(c=>c.destino && 'id' in e && c.destino.estanteriaId===e.id)
  if(moviles.length || giro || capas!==1) {
    if(!e.distribucion?.nichos && avisosDe(e).length) return {error:'Corregí la distribución para calcular la capacidad.'}
    const frente=medidaPositiva(ancho), profundidad=fondo.trim()?medidaPositiva(fondo):null
    const alto=altura.trim()?medidaPositiva(altura):null
    if(![ancho,fondo,altura].some(v=>v.trim())) return {}
    if(!frente || (fondo.trim()&&!profundidad) || (altura.trim()&&!alto)) return {error:'Ingresá medidas positivas en cm.'}
    if(!Number.isSafeInteger(capas)||capas<1||(!alto&&capas>1)||(!profundidad&&giro))
      return {error:'Para girar indicá el fondo. Para apilar indicá la altura y un límite entero de capas.'}
    let total=0, porNivel=0, porPosicion=0
    for(const {h,unidades} of espaciosUtiles(e as Estanteria,moviles)) {
      const destino=h.destino
      const actual=e.distribucion?.nichos?.[indice]
      const mismoNivel=destino.nivel===(actual?.nivel??nivel) && (actual || Math.floor(destino.posicion/100)===indice)
      for(const u of unidades) {
        const cantidad=unidadesEn(u,frente,profundidad,alto,giro,capas)
        total+=cantidad
        if(mismoNivel) {
          porNivel+=cantidad
          if(destino.posicion===(actual?.posicion??indice*100+posicion)) porPosicion+=cantidad
        }
      }
    }
    if(!Number.isSafeInteger(total)) return {error:'La cantidad supera la precisión de la calculadora.'}
    return {contenedores:!!moviles.length,restringida:true,resultado:{total,porFila:0,filas:0,posicion:porPosicion,nivel:porNivel}}
  }
  const nichos=e.distribucion?.nichos
  if(nichos) {
    const actual=nichos[indice] ?? nichos[0]!
    const anchoPosicion=actual.ancho
    if (![ancho,fondo,altura].some(v=>v.trim())) return {anchoPosicion}
    const frente=medidaPositiva(ancho)
    const profundidad=fondo.trim()?medidaPositiva(fondo):null
    const alto=altura.trim()?medidaPositiva(altura):null
    if (!frente || (fondo.trim()&&!profundidad) || (altura.trim()&&!alto)) return {error:'Ingresá medidas positivas en cm.'}
    const filas=profundidad?enteras(e.profundidad*100,profundidad):1
    const porAncho=(n:typeof actual)=>alto && n.alto<alto?0:enteras(n.ancho,frente)
    const total=nichos.reduce((s,n)=>s+porAncho(n)*filas,0)
    const porFila=porAncho(actual)
    if (!Number.isSafeInteger(total)) return {error:'La cantidad supera la precisión de la calculadora.'}
    return {anchoPosicion,resultado:{porFila,filas,posicion:porFila*filas,nivel:porFila*filas,total}}
  }
  const tramos = tramosDe(e)
  const avisos = tramos.flatMap(t => t.avisos)
  const niveles = (tramos[indice] ?? tramos[0]!).niveles
  posicion += indice*100
  if (avisos.length) return { error: 'Corregí la distribución para calcular la capacidad.' }
  const seleccionado = niveles[nivel - 1] ?? niveles[0]!
  const celda = seleccionado.espacios[posicion%100 - 1] ?? seleccionado.espacios[0]!
  const anchoPosicion = celda.anchoCm
  if (![ancho, fondo, altura].some(s => s.trim())) return { anchoPosicion }
  const frente = medidaPositiva(ancho)
  const profundidad = fondo.trim() ? medidaPositiva(fondo) : null
  const alto = altura.trim() ? medidaPositiva(altura) : null
  if (!frente || (fondo.trim() && !profundidad) || (altura.trim() && !alto))
    return { anchoPosicion, error: 'Ingresá el ancho y medidas positivas en cm.' }
  const regiones = regionesDe(e)
  const filasDe = (n: number, i: number) => profundidad === null ? 1 :
    regiones(n, i).reduce((s, r) => s + enteras(r.cm, profundidad), 0)
  const filas = filasDe(seleccionado.nivel, posicion)
  const porFrente = (c: typeof celda) => alto && alto > c.alturaCm ? 0 : enteras(c.anchoCm, frente)
  const porNivel = (n: typeof seleccionado, tramo = indice) => n.espacios.reduce((s,c,i) => s + porFrente(c) * filasDe(n.nivel, tramo*100+i+1), 0)
  const total = tramos.reduce((a,t) => a+t.niveles.reduce((s,n) => s + porNivel(n,t.indice),0),0)
  if (!Number.isSafeInteger(total)) return { anchoPosicion, error: 'La cantidad supera la precisión de la calculadora.' }
  if (alto && tramos.flatMap(t=>t.niveles).every(n => n.espacios.every(c => alto > c.alturaCm)))
    return { anchoPosicion, error: 'La caja supera la altura útil. Entran 0 unidades.' }
  const porFila = porFrente(celda)
  const porCara = accesoDe(e) && profundidad ? regiones(seleccionado.nivel, posicion)
    .map(r => ({ cara: r.cara, cantidad: porFila * enteras(r.cm, profundidad) })) : null
  return { anchoPosicion, ...(porCara ? { porCara } : {}), resultado: { porFila, filas, posicion: porFila * filas, nivel: porNivel(seleccionado), total } }
}
