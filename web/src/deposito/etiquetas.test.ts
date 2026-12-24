import { describe, expect, it } from 'vitest'
import { BarcodeFormat, BinaryBitmap, Code128Reader, DecodeHintType, GlobalHistogramBinarizer, RGBLuminanceSource } from '@zxing/library'
import { code128, modulosConSilencio, rectangulosDe, SILENCIO } from './code128'
import { planoEjemplo } from './ejemplo'
import { codigoUbicacion, ZONAS } from './modelo'
import {
  anchoMinimo, CODIGO_MAS_LARGO, elegirModulo, errorFormato, ETIQUETA_PRUEBA, filtrar, FORMATO_A4, FORMATO_ROLLO, grillaA4, paginas,
  ordenFisico, type Etiqueta,
} from './etiquetas'

it('combina sector, tramo y nivel y permite reimprimir con el mismo id',()=>{
  const base={...ETIQUETA_PRUEBA,estanteriaId:'rack',sector:'Norte',tramo:2,nivel:3,impresa:true}
  const filtro={alcance:'sector' as const,valor:'Norte',tramo:2,nivel:3,soloPendientes:false}
  const lista=[base,{...base,sector:'Sur'},{...base,nivel:2},{...base,tramo:1}]
  expect(filtrar(lista,filtro)).toEqual([base])
  expect(filtrar(lista,{...filtro,soloPendientes:true})).toEqual([])
})

it('ordena por geometría del nicho y del contenedor antes que por código',()=>{
  const base:Etiqueta={...ETIQUETA_PRUEBA,estanteriaId:'rack',nichoZ:0,nichoX:0}
  const caja={...base,contenedor:'Cajon' as const,contenedorZ:0}
  const lista=[{...base,id:'alto',nichoZ:40},{...caja,id:'derecha',contenedorX:20},
    {...base,id:'otro',nichoX:50},{...caja,id:'izquierda',contenedorX:0},{...base,id:'padre'}]
  expect(lista.sort(ordenFisico).map(e=>e.id)).toEqual(['padre','izquierda','derecha','otro','alto'])
})

/**
 * Dibuja las barras como una imagen en escala de grises (negro sobre blanco, con la zona de silencio) y la lee con
 * ZXing, un decodificador que no tiene nada que ver con el código que las genera.
 */
function leer(texto: string, pixelesPorModulo = 2): string {
  const barras = code128(texto)
  const ancho = (barras.modulos + 2 * SILENCIO) * pixelesPorModulo
  const alto = 24
  const fila = new Uint8ClampedArray(ancho).fill(255)
  for (const r of rectangulosDe(barras))
    fila.fill(0, r.x * pixelesPorModulo, (r.x + r.ancho) * pixelesPorModulo)
  const imagen = new Uint8ClampedArray(ancho * alto)
  for (let y = 0; y < alto; y++) imagen.set(fila, y * ancho)
  const fuente = new RGBLuminanceSource(imagen, ancho, alto)
  const hints = new Map<DecodeHintType, unknown>([[DecodeHintType.POSSIBLE_FORMATS, [BarcodeFormat.CODE_128]], [DecodeHintType.PURE_BARCODE, true]])
  const resultado = new Code128Reader().decode(new BinaryBitmap(new GlobalHistogramBinarizer(fuente)), hints)
  expect(resultado.getBarcodeFormat()).toBe(BarcodeFormat.CODE_128)
  return resultado.getText()
}

describe('Code 128', () => {
  it('cada código generado se lee con un decodificador y devuelve el texto exacto, incluido el más largo', () => {
    let n = 0
    const d = planoEjemplo(() => `id-${n++}`)
    const codigos = [
      ...d.estanterias.flatMap((e) => Array.from({ length: e.niveles * e.posicionesPorNivel }, (_, i) =>
        codigoUbicacion(e, Math.floor(i / e.posicionesPorNivel) + 1, (i % e.posicionesPorNivel) + 1))),
      ...d.zonas.map((z) => z.codigo),
      ...Object.values(ZONAS).map((z) => `${z.codigo}-2`),
      CODIGO_MAS_LARGO, 'P01-E01-N01', 'P01-E01-B01', 'P99-E99-B20-C99', 'ZONA-DE-20-LETRAS-X1',
    ]
    expect(codigos.length).toBeGreaterThan(150)
    for (const codigo of codigos) expect(leer(codigo)).toBe(codigo)
    // También a un píxel por módulo, como una impresora térmica de 203 ppp con el módulo de 0,125 mm (la peor lectura).
    expect(leer(CODIGO_MAS_LARGO, 1)).toBe(CODIGO_MAS_LARGO)
  })

  it('arranca con el inicio B y termina con la parada; el dígito de control es el de la norma', () => {
    const b = code128('P01')
    expect(b.anchos.slice(0, 6).join('')).toBe('211214')
    expect(b.anchos.slice(-7).join('')).toBe('2331112')
    // 104 + 48·1 + 16·2 + 17·3 = 235 → 235 mod 103 = 29 → «322211».
    expect(b.anchos.slice(-13, -7).join('')).toBe('322211')
    // Cada símbolo suma 11 módulos; la parada, 13.
    expect(b.modulos).toBe(11 * 5 + 13)
    expect(() => code128('Ñ')).toThrow()
  })
})

describe('medidas de la etiqueta', () => {
  it('el código más largo entra en el rollo de 100 × 50 y en la hoja A4 de 70 × 37 sin bajar de 0,25 mm', () => {
    expect(modulosConSilencio(CODIGO_MAS_LARGO)).toBe(220)
    expect(elegirModulo([CODIGO_MAS_LARGO], FORMATO_ROLLO.ancho)).toBe(0.375)
    expect(elegirModulo([CODIGO_MAS_LARGO], FORMATO_A4.ancho)).toBe(0.25)
    expect(anchoMinimo(CODIGO_MAS_LARGO)).toBe(59)
  })

  it('si no entra, no lo achica: avisa (null)', () => {
    expect(elegirModulo([CODIGO_MAS_LARGO], 58)).toBeNull()
    expect(elegirModulo(['P01-E01-N01'], 58)).not.toBeNull()
  })

  it('A4 de 3 × 8, el rollo de a una por página, y medidas imposibles', () => {
    expect(grillaA4(FORMATO_A4)).toEqual({ columnas: 3, filas: 8, porHoja: 24 })
    expect(paginas(Array.from({ length: 50 }, (_, i) => i), FORMATO_A4).map((p) => p.length)).toEqual([24, 24, 2])
    expect(paginas([1, 2, 3], FORMATO_ROLLO)).toEqual([[1], [2], [3]])
    expect(errorFormato({ tipo: 'a4', ancho: 220, alto: 30 })).not.toBeNull()
    expect(errorFormato(FORMATO_ROLLO)).toBeNull()
  })

  it('elige por pasillo, estantería, zona o sólo las pendientes', () => {
    const e = (codigo: string, pasillo: number | null, numero: number | null, impresa: boolean, zonaId: string | null = null): Etiqueta => ({
      ...ETIQUETA_PRUEBA, id: codigo, codigo, pasillo, numero, impresa, zonaId, estanteriaId: zonaId ? null : 'e',
    })
    const lista = [e('P01-E01-N01', 1, 1, true), e('P01-E02-N01', 1, 2, false), e('P02-E01-N01', 2, 1, false), e('RECEPCION', null, null, false, 'z1')]
    const codigos = (l: Etiqueta[]) => l.map((x) => x.codigo)
    expect(codigos(filtrar(lista, { alcance: 'pasillo', valor: '1', soloPendientes: false }))).toEqual(['P01-E01-N01', 'P01-E02-N01'])
    expect(codigos(filtrar(lista, { alcance: 'pasillo', valor: '1', soloPendientes: true }))).toEqual(['P01-E02-N01'])
    expect(codigos(filtrar(lista, { alcance: 'estanteria', valor: 'P02-E01', soloPendientes: false }))).toEqual(['P02-E01-N01'])
    expect(codigos(filtrar(lista, { alcance: 'zona', valor: '', soloPendientes: false }))).toEqual(['RECEPCION'])
    expect(codigos(filtrar(lista, { alcance: 'todas', valor: '', soloPendientes: true }))).toEqual(['P01-E02-N01', 'P02-E01-N01', 'RECEPCION'])
  })
})
