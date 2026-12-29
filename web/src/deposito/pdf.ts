import { OPS, Util, getDocument, GlobalWorkerOptions } from 'pdfjs-dist'
import worker from 'pdfjs-dist/build/pdf.worker.min.mjs?url'
import { adentro, area, errorContorno, MAXIMO_PUNTOS } from './contorno'
import { escalar, type Figura } from './escalaPdf'
import type { Punto } from './modelo'

GlobalWorkerOptions.workerSrc = worker

const trazos = new Set<number>([
  OPS.stroke, OPS.closeStroke, OPS.fillStroke, OPS.eoFillStroke,
  OPS.closeFillStroke, OPS.closeEOFillStroke,
])

// PDF.js 5.4 empaqueta moveTo, lineTo y closePath como 0, 1 y 4.
// Descartar curvas y trazos abiertos evita inventar paredes.
function poligono(datos: Float32Array, matriz: number[]) {
  const puntos: Punto[] = []
  if (datos.length > (MAXIMO_PUNTOS + 2) * 3 + 1) return []
  const cerrado = datos.at(-1) === 4 && datos.length % 3 === 1
  for (let i = 0; i < datos.length - Number(cerrado); i += 3) {
    if (datos[i] !== (i ? 1 : 0) || i + 2 >= datos.length) return []
    const x = datos[i+1]!, y = datos[i+2]!
    puntos.push({ x: matriz[0]! * x + matriz[2]! * y + matriz[4]!,
      y: matriz[1]! * x + matriz[3]! * y + matriz[5]! })
  }
  const fin = puntos.at(-1)
  if (!fin) return []
  // Algunos planos empiezan con una línea indicadora antes del perímetro.
  const inicio = puntos.findIndex(p => Math.hypot(fin.x-p.x, fin.y-p.y) < 0.01)
  if (inicio < puntos.length - 1) return puntos.slice(inicio, -1)
  return cerrado ? puntos : []
}

export async function leerPdf(file: Blob, raster:number[] = []): Promise<Figura[]> {
  const tarea = getDocument({ data: new Uint8Array(await file.arrayBuffer()), isEvalSupported: false })
  const figuras: Figura[] = []
  try {
    const pdf = await tarea.promise
    for (let pagina = 1; pagina <= pdf.numPages; pagina++) {
      const hoja = await pdf.getPage(pagina)
      const vista = hoja.getViewport({ scale: 1 })
      const { fnArray, argsArray } = await hoja.getOperatorList()
      if(fnArray.some(op=>op===OPS.paintImageXObject || op===OPS.paintInlineImageXObject || op===OPS.paintImageMaskXObject || op===OPS.paintImageXObjectRepeat)) raster.push(pagina)
      let matriz = vista.transform
      const pila: number[][] = []
      const grupos: Punto[][][] = []
      for (const [i, op] of fnArray.entries()) {
        const args = argsArray[i]
        if (op === OPS.save || op === OPS.paintFormXObjectBegin) {
          pila.push(matriz)
          if (op === OPS.paintFormXObjectBegin && args[0]) matriz = Util.transform(matriz, args[0])
        } else if (op === OPS.restore || op === OPS.paintFormXObjectEnd) {
          matriz = pila.pop() ?? matriz
        } else if (op === OPS.transform) matriz = Util.transform(matriz, args)
        else if (op === OPS.constructPath && trazos.has(args[0]) && args[1]?.[0]) {
          const puntos = poligono(args[1][0], matriz)
          const a = Math.abs(area(puntos))
          const fraccion = a / (vista.width * vista.height)
          // Descartar símbolos pequeños y el marco de la hoja.
          if (fraccion < .002 || fraccion > .94 || errorContorno(escalar(puntos, 100))) continue
          const grupo = grupos.find(([base]) => base!.length === puntos.length &&
            puntos.every((p,j) => Math.hypot(p.x-base![j]!.x,p.y-base![j]!.y) < Math.sqrt(a)*.025))
          if (grupo) grupo.push(puntos)
          else grupos.push([puntos])
        }
      }
      if (grupos.length) {
        const etiquetas = (await hoja.getTextContent()).items.flatMap(item => {
          if (!('str' in item)) return []
          const m = item.str.match(/([\d]+(?:[.,]\d+)?)\s*m[²2]/i)
          if (!m) return []
          const [x,y] = vista.convertToViewportPoint(item.transform[4],item.transform[5])
          return [{ x:x!, y:y!, valor:Number(m[1]!.replace(',', '.')) }]
        })
        for (const grupo of grupos) {
          const borde = grupo[0]!.map((_,j) => ({
            x: grupo.reduce((s,g) => s+g[j]!.x,0)/grupo.length,
            y: grupo.reduce((s,g) => s+g[j]!.y,0)/grupo.length,
          }))
          const dentro = etiquetas.filter(p => adentro(p,borde))
          figuras.push({ pagina, puntos: escalar(borde, Math.abs(area(borde))), superficie: dentro.length === 1 ? dentro[0]!.valor : undefined })
        }
      }
      hoja.cleanup()
    }
    return figuras.sort((a,b) => Number(!!b.superficie)-Number(!!a.superficie))
  } finally {
    await tarea.destroy()
  }
}

export async function paginaRaster(file:Blob,pagina:number){
  const tarea=getDocument({data:new Uint8Array(await file.arrayBuffer()),isEvalSupported:false})
  try{
    const hoja=await (await tarea.promise).getPage(pagina)
    const original=hoja.getViewport({scale:1})
    const viewport=hoja.getViewport({scale:1800/Math.max(original.width,original.height)})
    const canvas=document.createElement('canvas')
    canvas.width=Math.ceil(viewport.width)
    canvas.height=Math.ceil(viewport.height)
    await hoja.render({canvas,canvasContext:canvas.getContext('2d')!,viewport}).promise
    return canvas
  }finally{await tarea.destroy()}
}
