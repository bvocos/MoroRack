<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import {
  AmbientLight, BoxGeometry, BufferGeometry, Color, DirectionalLight, DoubleSide, Euler, Float32BufferAttribute, HemisphereLight,
  InstancedMesh, LineBasicMaterial, LineSegments, Matrix4, Mesh, MeshBasicMaterial, MeshLambertMaterial, PerspectiveCamera, PlaneGeometry, Path, Plane,
  TOUCH, Quaternion, Raycaster, Scene, Shape, ShapeGeometry, Vector2, Vector3, WebGLRenderer, type Material, type Object3D,
} from 'three'
import { alturaVisual } from './estaciones'
import { capas, oclusion, volumen, primerVisible } from './oclusion'
import { OrbitControls } from 'three/examples/jsm/controls/OrbitControls.js'
import {
  ALTO_PARED, armarEscena, contenedoresPorMueble, indexarEscena, ubicacionesDeMueble, buscar, DESDE_ARRIBA, direccionGeneral, encuadre, giroTres, grillaDentro, paredesDe, puntosDelDeposito,
  vistaDePasillo, type Caja, type Punto3, type Ubicacion3D,
} from './escena'
import { accesoDe, type Cara } from './acceso'
import { frenteCajon, partesDe, type Parte } from './muebles3d'
import { almacena, conCajones, ficha } from './mobiliario'
import { formaDelPlano } from './contorno'
import { codigoEstanteria, ZONAS, type Documento, type Sector, type Zona } from './modelo'

/**
 * El depósito en 3D, armado con el mismo documento que el editor (guardado o no). Usa instancias (pocas llamadas de
 * dibujo aunque haya miles de ubicaciones) y dibuja sólo cuando algo cambia: quieto no gasta batería.
 */
import type { PreviaMovimiento } from './movimiento'
/**
 * resaltados: códigos de ubicaciones, zonas o sectores a marcar (dónde está un producto); la cámara va a la primera.
 * elegir: para elegir dónde guardar desde Stock, sin editar nada. Tocar un mueble avisa el mueble y, si se tocó una caja, la
 * ubicación por Id; tocar el piso de una zona o un sector avisa esa ubicación (si hay un mueble encima, gana el mueble). No
 * le saca el foco al campo de la pistola ni mueve la cámara al cambiar lo elegido. idDe: el Id de la ubicación de un código.
 */
import type { NivelPlano } from './plantas'
const props = defineProps<{ niveles?:NivelPlano[]; compacta?:boolean; busquedaMovil?:HTMLElement|null; opcionesMovil?:HTMLElement|null; conjunto?:string[]; fijos?:Set<string>; ocupacion?:Map<string,string>; movimiento?: PreviaMovimiento | null; editable?: boolean; documento: Documento; seleccion?: string | null; resaltados?: string[] | null
  elegir?: boolean; idDe?: (codigo: string) => string | undefined }>()
const emit = defineEmits<{
  arrastreInicio: [id: string]
  arrastre: [id: string, dx: number, dy: number]
  arrastreFin: [id: string, movido: boolean]
  contexto:[id:string,event:MouseEvent]
  seleccionar: [id: string | null,sumar?:boolean]
  elegirMueble: [estanteriaId: string, ubicacionId: string | null]
  elegirUbicacion: [ubicacionId: string] }>()

const contenedor = ref<HTMLDivElement | null>(null)
const sinWebGL = ref(false)
export type CamaraMovil = { ojo: number[]; mira: number[]; pasillo: number | null }
const camaraMovil = defineModel<CamaraMovil>('camaraMovil')
let encuadreManual = false
const fichaAbierta = defineModel<boolean>('fichaAbierta', { default: false })
// Después de orbitar, el navegador puede suprimir el clic sintético del primer toque.
const toqueFicha = ref(false)
function terminarToqueFicha(evento: TouchEvent) {
  if (!toqueFicha.value || evento.touches.length || !evento.cancelable) return
  evento.preventDefault()
  fichaAbierta.value = !fichaAbierta.value
}
const dedos=new Set<number>()
const buscado = ref('')
const noEncontrado = ref('')
const pasillo = ref<number | null>(null)
const seleccionLocal = ref<string | null>(null)
const codigoDetalle = ref<string | null>(null)
/** Las paredes se pueden ocultar para mirar las estanterías de la orilla. */
const verParedes = ref(true)
const forma = computed(() => formaDelPlano(props.documento.plano))

// Vue invalida sólo los muebles cuyas medidas o configuración cambiaron.
const moviles = computed(()=>contenedoresPorMueble(props.documento))
const grupos = computed(() => {
  const d=props.documento
  return d.estanterias.map(e=>computed(()=>{
    const contenedores=moviles.value.get(e.id)
    const ubicaciones=ubicacionesDeMueble(e,contenedores)
    const frentes=ubicaciones.flatMap(u=>u.ocupado || u.contenedor ? [] : frenteCajon(e,u))
    return {id:e.id, firma:JSON.stringify([e,contenedores]), ubicaciones, estructura:partesDe(e), frentes}
  }))
})
const muebles = computed(()=>grupos.value.map(g=>g.value))
const escena = computed(() => indexarEscena(props.documento,muebles.value.flatMap(g=>g.ubicaciones)))
const compartida = computed(() => {
  const u = escena.value.porCodigo.get(elegida.value?.titulo ?? '')
  return u?.cara === 'AB' ? u : null
})
function verCara(cara: 'A' | 'B') {
  if (compartida.value) irA({ ...compartida.value, cara })
}
const pasillos = computed(() => [...escena.value.estanteriasPorPasillo.keys()].sort((a, b) => a - b))
const sectores = computed(() => new Map((props.niveles?.flatMap(n=>n.documento.sectores) ?? props.documento.sectores).map((s) => [s.id, s])))
const estanterias = computed(() => new Map((props.niveles?.flatMap(n=>n.documento.estanterias) ?? props.documento.estanterias).map((e) => [e.id, e])))
const marcados = computed(() => new Set(props.resaltados ?? []))
/** Lo que de verdad quedó pintado (códigos que existen en la escena): las pruebas de pantalla lo leen del atributo. */
const pintadas = ref<string[]>([])

let renderer: WebGLRenderer | null = null
let camara: PerspectiveCamera | null = null
let controles: OrbitControls | null = null
let mundo: Scene | null = null
let observador: ResizeObserver | null = null
let cuadroPedido = 0
let animacion = 0
let piezas: Object3D[] = []
let cajas: InstancedMesh | null = null
let tablas: InstancedMesh | null = null
let zonasMallas: Mesh[] = []
let sectoresMallas: Mesh[] = []
let paredes: InstancedMesh | null = null
let resaltada = -1
const geometriaCaja = new BoxGeometry(1, 1, 1)
const blanco = new Color('#ffffff')
const naranja = new Color('#e8873a')
const sinSector = new Color('#90a4ae')
let partes: Parte[] = []
const automatica = ref(true)
watch(automatica, pedirCuadro)
let filtro = oclusion([])
let lotes: ReturnType<typeof capas>[] = []
const aplicarAlpha = (id:string,a:number) => lotes.forEach(l=>l.aplicar(id,a))
const colorParte = (p: Parte, id?: string | null) => {
  const color = new Color(props.ocupacion?.get(p.codigo??p.id)??p.color)
  return id === p.id || props.conjunto?.includes(p.id) ? color.lerp(tablaElegida, .48) : color
}
const tablaElegida = new Color('#d16f21')

// Medición (sólo en desarrollo): cuánto tarda en armarse y cuántas veces dibuja.
// `pantalla`: dónde cae en la pantalla un punto del plano (metros; z, la altura), para que las pruebas toquen el 3D de verdad.
const medicion = {
  armados: 0, armado: 0, dibujos: 0, ultimoDibujo: 0,
  matrizUbicacion(codigo:string) {
    const i=escena.value.ubicaciones.findIndex(u=>u.codigo===codigo)
    return i<0 ? null : cajas?.instanceMatrix.array.slice(i*16,i*16+16)
  },
  instanciasTransparentes: () => lotes.map(l => l.velo.count),
  pantalla(x: number, y: number, z = 0): { x: number; y: number } | null {
    if (!renderer || !camara) return null
    const p = new Vector3(x, z, y).project(camara)
    const caja = renderer.domElement.getBoundingClientRect()
    return { x: caja.left + ((p.x + 1) / 2) * caja.width, y: caja.top + ((1 - p.y) / 2) * caja.height }
  },
}
if (import.meta.env.DEV) (window as unknown as { __vista3d: typeof medicion }).__vista3d = medicion

function pedirCuadro() {
  if (cuadroPedido || !renderer) return
  cuadroPedido = requestAnimationFrame(() => {
    cuadroPedido = 0
    dibujar()
  })
}

function dibujar() {
  if (!renderer || !mundo || !camara) return
  const t = performance.now()
  // Ganar precisión al alejarse sin recortar objetos al inspeccionarlos de cerca.
  if(controles) {
    const cerca=Math.max(.05,Math.min(.25,controles.getDistance()*.006))
    if(Math.abs(camara.near-cerca)>.001) {
      camara.near=cerca
      camara.updateProjectionMatrix()
    }
  }
  if (controles && filtro.actualizar(camara,controles.target,props.seleccion,automatica.value,t,aplicarAlpha)) pedirCuadro()
  for (const lote of lotes) lote.sincronizar()
  renderer.render(mundo, camara)
  medicion.dibujos++
  medicion.ultimoDibujo = performance.now() - t
}

const m = new Matrix4()
const q = new Quaternion()
const eje = new Euler()
const pos = new Vector3()
const esc = new Vector3()
function matriz(c: Caja): Matrix4 {
  eje.set(0, giroTres(c.rotacion), 0)
  q.setFromEuler(eje)
  return m.compose(pos.set(c.x, c.z, c.y), q, esc.set(c.ancho, c.alto, c.profundidad))
}

function instancias(lista: Caja[], material: Material, colores?: Color[]): InstancedMesh {
  const malla = new InstancedMesh(geometriaCaja, material, Math.max(lista.length, 1))
  malla.count = lista.length
  lista.forEach((c, i) => {
    malla.setMatrixAt(i, matriz(c))
    if (colores) malla.setColorAt(i, colores[i]!)
  })
  malla.instanceMatrix.needsUpdate = true
  if (malla.instanceColor) malla.instanceColor.needsUpdate = true
  malla.computeBoundingSphere()
  return malla
}

/** Un rectángulo en el piso (sector o zona), con su borde. */
function piso(r: { x: number; y: number; ancho: number; largo: number; rotacion: number }, color: string, opacidad: number, altura: number): Mesh {
  const malla = new Mesh(new PlaneGeometry(r.ancho, r.largo), new MeshBasicMaterial({ color, transparent: true, opacity: opacidad, depthWrite: false, side: DoubleSide }))
  malla.rotation.set(-Math.PI / 2, 0, 0)
  malla.rotateOnWorldAxis(new Vector3(0, 1, 0), giroTres(r.rotacion))
  malla.position.set(r.x, altura, r.y)
  const [mx, my] = [r.ancho / 2, r.largo / 2]
  const borde = new BufferGeometry()
  borde.setAttribute('position', new Float32BufferAttribute([-mx, -my, 0, mx, -my, 0, mx, -my, 0, mx, my, 0, mx, my, 0, -mx, my, 0, -mx, my, 0, -mx, -my, 0], 3))
  malla.add(new LineSegments(borde, new LineBasicMaterial({ color })))
  return malla
}

/** La grilla de un metro, sólo dentro del depósito. */
function grilla(): LineSegments {
  const v: number[] = []
  for (const [x1, y1, x2, y2] of grillaDentro(forma.value, 1, props.documento.plano.exclusiones ?? [])) v.push(x1!, 0.002, y1!, x2!, 0.002, y2!)
  const g = new BufferGeometry()
  g.setAttribute('position', new Float32BufferAttribute(v, 3))
  return new LineSegments(g, new LineBasicMaterial({ color: '#d8d4c8' }))
}

function liberar(o: Object3D) {
  o.traverse((x) => {
    const malla = x as Mesh
    if (malla.geometry && malla.geometry !== geometriaCaja) malla.geometry.dispose()
    const material = malla.material as Material | Material[] | undefined
    if (Array.isArray(material)) material.forEach((mm) => mm.dispose())
    else material?.dispose()
    if (x instanceof InstancedMesh) x.dispose()
  })
}

/** Vuelve a armar todo desde el documento. Con miles de ubicaciones tarda unos milisegundos. */
function armar() {
  if (!mundo) return
  const inicio = performance.now()
  for (const p of piezas) { mundo.remove(p); liberar(p) }
  piezas = []
  const d = props.documento
  const agregar = (o: Object3D) => { mundo!.add(o); piezas.push(o) }

  // El piso con la forma real. La figura se arma con Y invertido: al acostarla, el Y del plano queda como Z.
  const figura = new Shape(forma.value.map((p) => new Vector2(p.x, -p.y)))
  const huecos = d.plano.exclusiones ?? []
  for (const h of huecos) figura.holes.push(new Path(h.map(p => new Vector2(p.x, -p.y))))
  const suelo = new Mesh(new ShapeGeometry(figura), new MeshLambertMaterial({ color: '#f4f1e8', side: DoubleSide }))
  suelo.rotation.x = -Math.PI / 2
  agregar(suelo)
  agregar(grilla())
  const niveles = props.niveles ?? []
  for (const [i,n] of niveles.entries()) {
    if (!i) continue
    const altura=n.elevacion-niveles[0]!.elevacion
    const doc=n.documento
    const borde=formaDelPlano(doc.plano)
    const formaPiso=new Shape(borde.map(p=>new Vector2(p.x,-p.y)))
    for(const h of doc.plano.exclusiones??[])formaPiso.holes.push(new Path(h.map(p=>new Vector2(p.x,-p.y))))
    const base=new Mesh(new ShapeGeometry(formaPiso),new MeshLambertMaterial({color:'#c6dedc',transparent:true,opacity:.36,depthWrite:false,side:DoubleSide}))
    base.rotation.x=-Math.PI/2
    base.position.y=altura
    agregar(base)
    const muebles=doc.estanterias.flatMap(partesDe)
    const objetos=armarEscena(doc).ubicaciones
    const estructura=instancias(muebles,new MeshLambertMaterial(),muebles.map(p=>colorParte(p,null)))
    const contenido=instancias(objetos,new MeshLambertMaterial(),objetos.map(u=>colorDe(u)))
    const limites=instancias(paredesDe(borde,Math.min(ALTO_PARED,doc.plano.alto)),new MeshLambertMaterial({color:'#a39d8c'}))
    for(const m of [estructura,contenido,limites]){m.position.y=altura;agregar(m)}
    for(const s of doc.sectores)agregar(piso(s,s.color,.24,altura+.004))
    for(const z of doc.zonas)agregar(piso(z,'#ea9545',.36,altura+.008))
    const salto=n.elevacion-niveles[i-1]!.elevacion
    if(n.conexionX!=null && n.conexionY!=null && salto>0){
      const enlace=new Mesh(geometriaCaja,new MeshLambertMaterial({color:'#ec770f'}))
      enlace.scale.set(.35,salto,.35)
      enlace.position.set(n.conexionX,altura-salto/2,n.conexionY)
      agregar(enlace)
    }
  }
  // Bajas y transparentes: marcan la forma sin tapar lo que está contra la pared.
  paredes = instancias([forma.value, ...huecos].flatMap(h => paredesDe(h, Math.min(ALTO_PARED, d.plano.alto))), new MeshLambertMaterial({ color: '#a39d8c', transparent: true, opacity: 0.45, depthWrite: false }))
  paredes.visible = verParedes.value
  paredes.renderOrder = 1
  agregar(paredes)
  sectoresMallas = d.sectores.map((s) => {
    const malla = s.codigo && marcados.value.has(s.codigo) ? piso(s, naranja.getStyle(), 0.55, 0.004) : piso(s, s.color, 0.16, 0.004)
    malla.userData.sector = s.id
    agregar(malla)
    return malla
  })
  zonasMallas = d.zonas.map((z) => {
    const malla = marcados.value.has(z.codigo) ? piso(z, naranja.getStyle(), 0.7, 0.005) : piso(z, ZONAS[z.tipo].color, 0.35, 0.005)
    malla.userData.zona = z.id
    agregar(malla)
    return malla
  })

  armarMuebles()
  medicion.armados++
  medicion.armado = performance.now() - inicio
}

// Las cuatro mallas dinámicas se agregan al final, separadas del piso y las paredes.
function armarMuebles() {
  const d=props.documento
  const agregar = (o:Object3D) => { mundo!.add(o); piezas.push(o) }
  const lista = escena.value.ubicaciones
  partes = muebles.value.flatMap(g=>g.estructura).concat(muebles.value.flatMap(g=>g.frentes))
  tablas = instancias(partes, new MeshLambertMaterial({ color: '#ffffff' }), partes.map(p => colorParte(p, props.seleccion)))
  agregar(tablas)
  cajas = instancias(lista, new MeshLambertMaterial({ color: '#ffffff' }), lista.map((u) => colorDe(u)))
  agregar(cajas)
  filtro = oclusion(d.estanterias.map(e=>volumen({...e,alto:alturaVisual(e)})))
  lotes = [capas(tablas,partes.map(p=>p.id)),capas(cajas,lista.map(u=>u.estanteriaId))]
  for (const lote of lotes) agregar(lote.velo)
  resaltada = codigoDetalle.value ? lista.findIndex(u=>u.codigo===codigoDetalle.value) : -1
  if(resaltada>=0) resaltar(resaltada)
  seleccionAnterior = seleccionActual(props.seleccion)
  pedirCuadro()
}

function colorDe(u: Ubicacion3D): Color {
  if (marcados.value.has(u.codigo)) return naranja.clone()
  const tono=props.ocupacion?.get(u.codigo)
  if(tono) return new Color(tono)
  const mueble = estanterias.value.get(u.estanteriaId)!
  if (u.contenedor) return new Color(u.contenedor.conStock ? '#176e67' : '#9caebd')
  if (u.ocupado) return new Color('#e3e2da')
  if (u.cara === 'B') return new Color('#709bd1')
  if (conCajones(mueble)) return new Color('#252933')
  if (ficha(mueble).estructura === 'nichos') return new Color('#e3e2da')
  const id = mueble.sectorId
  const hex = id ? sectores.value.get(id)?.color : undefined
  return hex ? new Color(hex).lerp(blanco, 0.15) : sinSector
}

function resaltar(indice: number) {
  if (!cajas) return
  const lista = escena.value.ubicaciones
  if (resaltada >= 0 && lista[resaltada]) cajas.setColorAt(resaltada, colorDe(lista[resaltada]!))
  resaltada = indice
  if (indice >= 0) cajas.setColorAt(indice, naranja)
  if (cajas.instanceColor) {
    cajas.instanceColor.clearUpdateRanges()
    cajas.instanceColor.needsUpdate = true
  }
  pedirCuadro()
}

/** Pinta los resaltados (cajas y zonas) y, si se pide, va al primero. */
function aplicarResaltados(ir: boolean) {
  if (cajas) {
    escena.value.ubicaciones.forEach((u, i) => cajas!.setColorAt(i, colorDe(u)))
    if (cajas.instanceColor) {
      cajas.instanceColor.clearUpdateRanges()
      cajas.instanceColor.needsUpdate = true
    }
  }
  resaltada = -1
  for (const malla of zonasMallas) {
    const z = props.documento.zonas.find((x) => x.id === malla.userData.zona)
    if (!z) continue
    const [color, opacidad] = marcados.value.has(z.codigo) ? [naranja.getStyle(), 0.7] : [ZONAS[z.tipo].color, 0.35]
    const material = malla.material as MeshBasicMaterial
    material.color.set(color)
    material.opacity = opacidad
  }
  for (const malla of sectoresMallas) {
    const s = props.documento.sectores.find((x) => x.id === malla.userData.sector)
    if (!s) continue
    const marcado = !!s.codigo && marcados.value.has(s.codigo)
    const material = malla.material as MeshBasicMaterial
    material.color.set(marcado ? naranja.getStyle() : s.color)
    material.opacity = marcado ? 0.55 : 0.16
  }
  pedirCuadro()
  actualizarFoco(ir)
}

function actualizarFoco(ir: boolean) {
  pintadas.value = [
    ...escena.value.ubicaciones.filter(u => marcados.value.has(u.codigo)).map(u => u.codigo),
    ...props.documento.zonas.filter(z => marcados.value.has(z.codigo)).map(z => z.codigo),
    ...props.documento.sectores.filter(s => s.codigo && marcados.value.has(s.codigo)).map(s => s.codigo!),
  ]
  const primero = props.resaltados?.[0]
  if (!ir || !primero) return
  const u = escena.value.porCodigo.get(primero)
  const z = props.documento.zonas.find((x) => x.codigo === primero) ?? props.documento.sectores.find((x) => x.codigo === primero)
  if (u) { mostrarUbicacion(u); irA(u) }
  else if (z) { mostrarZona(z); irA({ x: z.x, y: z.y, z: 0, rotacion: z.rotacion }, Math.max(z.ancho, z.largo) + 2) }
}

const seleccionActual = (id?:string|null) => new Set([...(props.conjunto??[]), ...(id?[id]:[])])
let seleccionAnterior = new Set<string>()
function marcarEstanteria(id: string | null | undefined, todos=false) {
  if (!tablas?.instanceColor) return
  const seleccion=seleccionActual(id)
  const colores=tablas.instanceColor
  let cambio=false
  for (let i=0;i<partes.length;i++) {
    const parte=partes[i]!
    if(!todos && seleccion.has(parte.id)===seleccionAnterior.has(parte.id)) continue
    tablas.setColorAt(i,colorParte(parte,id))
    if(!todos) colores.addUpdateRange(i*3,3)
    cambio=true
  }
  seleccionAnterior=seleccion
  if(todos) colores.clearUpdateRanges()
  if(cambio) colores.needsUpdate=true
  pedirCuadro()
}

// El editor controla la selección. Sólo los visores sin esa prop eligen localmente.
function mostrarMueble(id: string | null) {
  if (props.seleccion === undefined) seleccionLocal.value = id
  codigoDetalle.value = null
}

function mostrarUbicacion(u: Ubicacion3D) {
  mostrarMueble(u.estanteriaId)
  codigoDetalle.value = u.codigo
}

function mostrarZona(z: Zona | Sector) {
  mostrarMueble(z.id)
}

const elegida = computed(() => {
  const id = props.seleccion === undefined ? seleccionLocal.value : props.seleccion
  if (!id) return null
  const u = codigoDetalle.value && escena.value.porCodigo.get(codigoDetalle.value)
  if (u && u.estanteriaId === id) return fichaUbicacion(u)
  const zona = sectores.value.get(id) ?? props.documento.zonas.find(z => z.id === id)
  if (zona) return fichaZona(zona)
  const e = estanterias.value.get(id)
  if (!e) return null
  return { titulo: ficha(e).nombre + ' · ' + codigoEstanteria(e),
    detalle: [...(accesoDe(e) ? ['A · frente oscuro · pasillo ' + e.pasillo, 'B · reverso azul · pasillo ' + accesoDe(e)!.pasilloB] : []), e.distribucion?.nichos ? e.distribucion.nichos.length+' nichos' : e.distribucion?.tramos ? e.distribucion.tramos.length + " tramos" : almacena(e) ? e.niveles + ' niveles, ' + e.posicionesPorNivel + ' por nivel' : 'Superficie de trabajo sin ubicaciones'] }
})

function fichaUbicacion(u: Ubicacion3D) {
  const e = estanterias.value.get(u.estanteriaId)
  if(u.contenedor) {
    const c=u.contenedor
    return {titulo:c.codigo,detalle:[(c.tipo==='Cajon'?'Cajón':'Contenedor')+' · '+(c.conStock?'Con stock':'Vacío'),
      'Ubicación '+u.padre, c.ancho+' × '+c.alto+' × '+c.fondo+' cm']}
  }
  const sector = e?.sectorId ? sectores.value.get(e.sectorId)?.nombre : undefined
  return {
    titulo: u.codigo,
    detalle: [
      `Sector: ${sector ?? 'sin sector'}`,
      ...(e?.distribucion?.nichos ? ['Nicho · '+u.codigo] : u.tramo ? ['Tramo '+u.tramo+' · Nivel '+u.nivel+' · Espacio '+u.posicion] : [
      `Nivel ${u.nivel} de ${e?.niveles ?? '?'} (el 1 es el de abajo)`]),
      ...(e && u.cara ? [u.cara === 'AB' ? 'Compartida · A por pasillo ' + e.pasillo + ' y B por pasillo ' + accesoDe(e)?.pasilloB :
        'Cara ' + u.cara + ' · pasillo ' + (u.cara === 'B' ? accesoDe(e)?.pasilloB : e.pasillo)] : []),
      ...(!e?.distribucion?.nichos && !u.tramo && e && e.posicionesPorNivel > 1 ? [`Posición ${u.posicion} de ${e.posicionesPorNivel}, desde la izquierda mirando el frente`] : []),
      e ? ficha(e).nombre + ' · ' + codigoEstanteria(e) : '',
      ...(e && conCajones(e) ? ['Cajón ilustrativo. No indica stock.'] : []),
    ],
  }
}

function fichaZona(z: Zona | Sector) {
  const nombre = 'tipo' in z ? `Zona ${z.nombre}` : `Sector ${z.nombre}`
  return { titulo: z.codigo ?? z.nombre, detalle: [nombre, `${z.ancho.toLocaleString('es-AR')} × ${z.largo.toLocaleString('es-AR')} m`] }
}

// ——— Cámara ———
function volar(ojo: Vector3, mira: Vector3, duracion = 650) {
  if (!camara || !controles) return
  cancelAnimationFrame(animacion)
  const [desde, hacia] = [camara.position.clone(), controles.target.clone()]
  const inicio = performance.now()
  const paso = (ahora: number) => {
    const t = Math.min((ahora - inicio) / duracion, 1)
    const s = t * t * (3 - 2 * t)
    camara!.position.lerpVectors(desde, ojo, s)
    controles!.target.lerpVectors(hacia, mira, s)
    controles!.update()
    dibujar()
    if (t < 1) animacion = requestAnimationFrame(paso)
  }
  animacion = requestAnimationFrame(paso)
}

const aTres = (p: Punto3) => new Vector3(p.x, p.z, p.y)
const aspecto = () => (contenedor.value ? contenedor.value.clientWidth / Math.max(contenedor.value.clientHeight, 1) : 1.5)

/** Que entre todo el depósito, se vea en una pantalla ancha o en un celular vertical. */
function encuadrar(arriba: boolean) {
  const { ancho, largo } = props.documento.plano
  const direccion = arriba ? DESDE_ARRIBA : direccionGeneral(ancho, largo, aspecto())
  const { ojo, mira } = encuadre(props.niveles?.flatMap(n=>puntosDelDeposito(n.documento,formaDelPlano(n.documento.plano))
    .map(p=>({...p,z:p.z+n.elevacion-props.niveles![0]!.elevacion}))) ?? puntosDelDeposito(props.documento, forma.value), direccion, camara?.fov ?? 50, aspecto())
  return { ojo: aTres(ojo), mira: aTres({ ...mira, z: arriba ? 0 : mira.z }) }
}

function vistaGeneral() {
  encuadreManual = false
  const { ojo, mira } = encuadrar(false)
  volar(ojo, mira)
  pasillo.value = null
}

function vistaDeArriba() {
  encuadreManual = false
  const { ojo, mira } = encuadrar(true)
  volar(ojo, mira)
  pasillo.value = null
}

function alternarParedes() {
  verParedes.value = !verParedes.value
  if (paredes) paredes.visible = verParedes.value
  pedirCuadro()
}

function verPasillo(n: number | null) {
  pasillo.value = n
  if (n === null) return
  encuadreManual = true
  const v = vistaDePasillo(escena.value.estanteriasPorPasillo.get(n) ?? [])
  if (v) volar(new Vector3(v.ojo.x, v.ojo.z, v.ojo.y), new Vector3(v.mira.x, v.mira.z, v.mira.y))
}

/** Delante del frente, un poco más arriba, mirando la caja. */
function irA(u: { x: number; y: number; z: number; rotacion: number; cara?: Cara }, distancia = 2.6) {
  encuadreManual = true
  const a = ((u.rotacion + (u.cara === 'B' ? 180 : 0)) * Math.PI) / 180
  const [fx, fy] = [-Math.sin(a), Math.cos(a)]
  volar(new Vector3(u.x + fx * distancia, u.z + 0.9, u.y + fy * distancia), new Vector3(u.x, u.z, u.y))
}

function buscarCodigo() {
  noEncontrado.value = ''
  const encontrado = buscar(props.documento, escena.value, buscado.value)
  if (!encontrado) { noEncontrado.value = `No hay ninguna ubicación «${buscado.value.trim()}».`; return }
  if (encontrado.tipo === 'ubicacion') {
    const u = encontrado.ubicacion
    resaltar(escena.value.ubicaciones.indexOf(u))
    mostrarUbicacion(u)
    emit('seleccionar', u.estanteriaId)
    irA(u)
  } else if (encontrado.tipo === 'estanteria') {
    const e = encontrado.estanteria
    resaltar(-1)
    mostrarMueble(e.id)
    emit('seleccionar', e.id)
    irA({ x: e.x, y: e.y, z: e.alto / 2, rotacion: e.rotacion }, Math.max(3, e.ancho * 1.6))
  } else {
    const z = encontrado.zona
    resaltar(-1)
    mostrarZona(z)
    emit('seleccionar', z.id)
    irA({ x: z.x, y: z.y, z: 0, rotacion: z.rotacion }, Math.max(z.ancho, z.largo) + 2)
  }
  if(props.compacta) {
    document.getElementById('b3d-codigo')?.blur()
    return
  }
  // La lectura siguiente reemplaza a ésta, como en Productos.
  window.setTimeout(() => (document.getElementById('b3d-codigo') as HTMLInputElement | null)?.select())
}

// ——— Tocar ———
const rayo = new Raycaster()
function impacto() {
  // Para elegir, también el piso de los sectores: queda debajo de las zonas y de los muebles, que ganan si están encima.
  const hits = rayo.intersectObjects([...(cajas ? [cajas] : []), ...(tablas ? [tablas] : []), ...zonasMallas, ...(props.elegir ? sectoresMallas : [])], false)
  return primerVisible(hits,filtro.ocultos,h=>h.instanceId==null ? undefined :
    h.object===tablas ? partes[h.instanceId]?.id : escena.value.ubicaciones[h.instanceId]?.estanteriaId)
}
const puntero = new Vector2()
let apoyo: { x: number; y: number } | null = null
let arrastre: { id: string; puntero: number; inicio: Vector3; plano: Plane; activo: boolean } | null = null
function apuntar(e: MouseEvent) {
  const caja = renderer!.domElement.getBoundingClientRect()
  puntero.set(((e.clientX - caja.left) / caja.width) * 2 - 1, -((e.clientY - caja.top) / caja.height) * 2 + 1)
  rayo.setFromCamera(puntero, camara!)
}

function contexto(e:MouseEvent) {
  if(!renderer||!camara||e.target!==renderer.domElement) return
  e.preventDefault()
  if(!apoyo||Math.hypot(e.clientX-apoyo.x,e.clientY-apoyo.y)>6) return
  apuntar(e)
  const hit=impacto()
  if(hit?.instanceId==null) return
  const id=hit.object===tablas?partes[hit.instanceId]?.id:escena.value.ubicaciones[hit.instanceId]?.estanteriaId
  if(id) emit('contexto',id,e)
}
function alApoyar(e: PointerEvent) {
  if(e.pointerType==='touch') {
    dedos.add(e.pointerId)
    if(dedos.size>1) {apoyo=null;return}
  }
  if (arrastre) return
  apoyo = { x: e.clientX, y: e.clientY }
  if (e.shiftKey || e.ctrlKey || e.metaKey || !props.editable || e.button !== 0 || !renderer || !camara || !controles || e.pointerType === 'touch') return
  apuntar(e)
  const hit = impacto()
  if (hit?.instanceId == null) return
  const id = hit.object === tablas ? partes[hit.instanceId]?.id : escena.value.ubicaciones[hit.instanceId]?.estanteriaId
  if (!id || props.fijos?.has(id)) return
  cancelAnimationFrame(animacion)
  controles.enabled = false
  renderer.domElement.setPointerCapture(e.pointerId)
  arrastre = { id, puntero: e.pointerId, inicio: hit.point, plano: new Plane(new Vector3(0,1,0), -hit.point.y), activo: false }
}

function alMover(e: PointerEvent) {
  const a = arrastre
  if (!a || e.pointerId !== a.puntero || !apoyo) return
  if (!a.activo && Math.hypot(e.clientX - apoyo.x, e.clientY - apoyo.y) <= 6) return
  apuntar(e)
  const p = rayo.ray.intersectPlane(a.plano, new Vector3())
  if (!p) return
  if (!a.activo) {
    a.activo = true
    emit('seleccionar', a.id)
    emit('arrastreInicio', a.id)
  }
  emit('arrastre', a.id, p.x - a.inicio.x, p.z - a.inicio.z)
}

// Guardar los índices una vez por gesto. Las demás instancias no se mueven.
let instanciasMoviles: { malla: InstancedMesh; i: number; caja: Caja }[] = []
watch(() => props.movimiento, (p, previo) => {
  const id = p?.id ?? previo?.id
  if (!id) return
  const e = estanterias.value.get(id)
  if (!e) return
  if (p && !previo) {
    partes.forEach((caja,i) => { if (tablas && (caja.id === id || p.grupo?.has(caja.id))) instanciasMoviles.push({ malla: tablas, i, caja }) })
    escena.value.ubicaciones.forEach((caja,i) => { if (cajas && (caja.estanteriaId === id || p.grupo?.has(caja.estanteriaId))) instanciasMoviles.push({ malla: cajas, i, caja }) })
  }
  if (p || (previo && (e.x !== previo.x || e.y !== previo.y))) {
    for (const { malla,i,caja } of instanciasMoviles) {
      malla.setMatrixAt(i, matriz({ ...caja, x: caja.x + (p ? p.x - e.x : 0), y: caja.y + (p ? p.y - e.y : 0) }))
      malla.instanceMatrix.addUpdateRange(i*16,16)
      malla.instanceMatrix.needsUpdate = true
      malla.boundingSphere = null
    }
    pedirCuadro()
  }
  if (!p) instanciasMoviles = []
})
function alSoltar(e: PointerEvent) {
  dedos.delete(e.pointerId)
  if(e.type==='pointercancel') apoyo=null
  if (arrastre) {
    if (arrastre.puntero !== e.pointerId) return
    if (e.type === 'pointerup') alMover(e)
    const a = arrastre
    arrastre = null
    if (controles) controles.enabled = true
    if (a.activo) {
      emit('arrastreFin', a.id, e.type === 'pointerup')
      apoyo = null
      return
    }
    if (e.type !== 'pointerup') return
  }
  if (!apoyo || !renderer || !camara) return
  if(e.button===2) return
  const movido = Math.hypot(e.clientX - apoyo.x, e.clientY - apoyo.y)
  apoyo = null
  if (movido > 6) return
  const caja = renderer.domElement.getBoundingClientRect()
  puntero.set(((e.clientX - caja.left) / caja.width) * 2 - 1, -((e.clientY - caja.top) / caja.height) * 2 + 1)
  rayo.setFromCamera(puntero, camara)
  const golpe = impacto()
  if (props.elegir) { elegirCon(golpe); return }
  if (golpe?.object === cajas && golpe.instanceId !== undefined) {
    const u = escena.value.ubicaciones[golpe.instanceId]!
    resaltar(golpe.instanceId)
    mostrarUbicacion(u)
    emit('seleccionar', u.estanteriaId,e.ctrlKey||e.metaKey||e.shiftKey)
  } else if (golpe?.object === tablas && golpe.instanceId !== undefined) {
    const parte = partes[golpe.instanceId]!
    const u = parte.codigo && escena.value.porCodigo.get(parte.codigo)
    resaltar(u ? escena.value.ubicaciones.indexOf(u) : -1)
    if (u) mostrarUbicacion(u)
    else mostrarMueble(parte.id)
    emit('seleccionar', parte.id,e.ctrlKey||e.metaKey||e.shiftKey)
  } else if (golpe?.object.userData.zona) {
    const z = props.documento.zonas.find((x) => x.id === golpe.object.userData.zona)
    if (z) { resaltar(-1); mostrarZona(z); emit('seleccionar', z.id) }
  } else {
    resaltar(-1)
    mostrarMueble(null)
    emit('seleccionar', null)
  }
}

/** Modo elegir: el mueble tocado (con la ubicación, si se le acertó a una caja), o la zona o el sector del piso. */
function elegirCon(golpe: ReturnType<typeof impacto>) {
  const id = (codigo: string | null | undefined) => (codigo && props.idDe?.(codigo)) || null
  if (golpe?.object === cajas && golpe.instanceId !== undefined) {
    const u = escena.value.ubicaciones[golpe.instanceId]!
    resaltar(golpe.instanceId)
    mostrarUbicacion(u)
    emit('elegirMueble', u.estanteriaId, id(u.codigo))
  } else if (golpe?.object === tablas && golpe.instanceId !== undefined) {
    const parte = partes[golpe.instanceId]!
    const u = parte.codigo ? escena.value.porCodigo.get(parte.codigo) : undefined
    resaltar(u ? escena.value.ubicaciones.indexOf(u) : -1)
    if (u) mostrarUbicacion(u)
    else mostrarMueble(parte.id)
    emit('elegirMueble', parte.id, id(u?.codigo))
  } else if (golpe?.object.userData.zona) {
    const z = props.documento.zonas.find((x) => x.id === golpe.object.userData.zona)
    const ubicacion = id(z?.codigo)
    if (z && ubicacion) { mostrarZona(z); emit('elegirUbicacion', ubicacion) }
  } else if (golpe?.object.userData.sector) {
    const s = props.documento.sectores.find((x) => x.id === golpe.object.userData.sector)
    const ubicacion = id(s?.codigo)
    if (s && ubicacion) { mostrarZona(s); emit('elegirUbicacion', ubicacion) }
  }
}

onMounted(() => {
  const div = contenedor.value
  if (!div) return
  try {
    renderer = new WebGLRenderer({ antialias: true, precision: 'highp', powerPreference: props.compacta?'default':'high-performance' })
  } catch {
    sinWebGL.value = true
    return
  }
  let ancho = div.clientWidth
  let alto = div.clientHeight
  renderer.setPixelRatio(Math.min(window.devicePixelRatio, 2))
  renderer.setSize(ancho, alto)
  renderer.setClearColor('#e9e6dc')
  div.appendChild(renderer.domElement)
  renderer.domElement.addEventListener('pointerdown', alApoyar)
  renderer.domElement.addEventListener('pointerup', alSoltar)
  renderer.domElement.addEventListener('pointermove', alMover)
  renderer.domElement.addEventListener('pointercancel', alSoltar)

  mundo = new Scene()
  mundo.add(new HemisphereLight('#ffffff', '#b8b2a2', 1.6))
  mundo.add(new AmbientLight('#ffffff', 0.35))
  const sol = new DirectionalLight('#ffffff', 1.4)
  sol.position.set(-0.5, 1, 0.35)
  mundo.add(sol)

  camara = new PerspectiveCamera(50, ancho / Math.max(alto, 1), 0.05, 2000)
  controles = new OrbitControls(camara, renderer.domElement)
  controles.touches.ONE=TOUCH.ROTATE
  controles.touches.TWO=TOUCH.DOLLY_PAN
  controles.maxPolarAngle = Math.PI / 2 - 0.02
  controles.minDistance = 0.5
  controles.maxDistance = 600
  let gestoActivo = false
  controles.addEventListener('change', () => {
    if (gestoActivo) encuadreManual = true
    pedirCuadro()
  })
  controles.addEventListener('end', () => { gestoActivo = false })
  // Pararse antes de una animación de cámara la corta: el que toca manda.
  controles.addEventListener('start', () => {
    gestoActivo = true
    cancelAnimationFrame(animacion)
  })

  const anterior = props.compacta && camaraMovil.value
  if (anterior) {
    encuadreManual = true
    camara.position.fromArray(anterior.ojo)
    controles.target.fromArray(anterior.mira)
    pasillo.value = anterior.pasillo
  } else {
    const inicio = encuadrar(false)
    camara.position.copy(inicio.ojo)
    controles.target.copy(inicio.mira)
  }
  controles.update()
  armar()
  // armar ya asignó los colores de selección, ocupación y resaltados.
  if (marcados.value.size) actualizarFoco(true)

  observador = new ResizeObserver(() => {
    if (!renderer || !camara) return
    const { clientWidth, clientHeight } = div
    // setSize borra el canvas incluso al repetir las medidas del montaje.
    if (!clientWidth || !clientHeight || (clientWidth === ancho && clientHeight === alto)) return
    ancho = clientWidth
    alto = clientHeight
    const aspectoAnterior=camara.aspect
    renderer.setSize(ancho, alto)
    camara.aspect = ancho / alto
    camara.updateProjectionMatrix()
    const ajustar = props.compacta ? !encuadreManual : !elegida.value && !pasillo.value
    if (controles && ajustar && Math.abs(aspectoAnterior - camara.aspect) > .04) {
      const ajuste=encuadrar(camara.position.y-controles.target.y>controles.getDistance()*.99)
      cancelAnimationFrame(animacion)
      camara.position.copy(ajuste.ojo)
      controles.target.copy(ajuste.mira)
      controles.update()
    }
    pedirCuadro()
  })
  observador.observe(div)
})

// Mantener los índices de picking y sincronizar sólo el rango editado.
function actualizarInstancias<T extends Caja>(malla:InstancedMesh, inicio:number, lista:T[], color:(c:T)=>Color) {
  if(!lista.length) return
  lista.forEach((c,i)=>{
    malla.setMatrixAt(inicio+i,matriz(c))
    malla.setColorAt(inicio+i,color(c))
  })
  for(const atributo of [malla.instanceMatrix,malla.instanceColor!]) {
    atributo.addUpdateRange(inicio*atributo.itemSize,lista.length*atributo.itemSize)
    atributo.needsUpdate=true
  }
  malla.boundingSphere=null
}

const entorno=computed(()=>{
  const {plano,sectores,zonas}=props.documento
  return JSON.stringify([plano,sectores,zonas])
})
watch([entorno,muebles], ([base,actual],[previa,antes])=>{
  if(!mundo || !tablas || !cajas) return
  if(base!==previa || props.niveles?.length) return armar()
  const cambiaLote=actual.length!==antes.length || actual.some((g,i)=>{
    const a=antes[i]!
    return g.id!==a.id || g.estructura.length!==a.estructura.length ||
      g.frentes.length!==a.frentes.length || g.ubicaciones.length!==a.ubicaciones.length
  })
  if(cambiaLote) {
    for(const objeto of [tablas,cajas,...lotes.map(l=>l.velo)]) {
      mundo.remove(objeto)
      liberar(objeto)
      piezas.splice(piezas.indexOf(objeto),1)
    }
    armarMuebles()
    return
  }
  let estructura=0, ubicacion=0, frente=actual.reduce((n,g)=>n+g.estructura.length,0)
  for(const [i,g] of actual.entries()) {
    if(g.firma!==antes[i]!.firma) {
      const e=props.documento.estanterias[i]!
      filtro.mover(i,volumen({...e,alto:alturaVisual(e)}))
      for(const [inicio,lista] of [[estructura,g.estructura],[frente,g.frentes]] as const) {
        lista.forEach((p,j)=>{ partes[inicio+j]=p })
        actualizarInstancias(tablas,inicio,lista,p=>colorParte(p,props.seleccion))
      }
      actualizarInstancias(cajas,ubicacion,g.ubicaciones,u=>u.codigo===codigoDetalle.value?naranja:colorDe(u))
    }
    estructura+=g.estructura.length
    frente+=g.frentes.length
    ubicacion+=g.ubicaciones.length
  }
  pedirCuadro()
})
watch(()=>props.conjunto,()=>marcarEstanteria(props.seleccion))
watch(codigoDetalle, codigo => { if (props.compacta && codigo) fichaAbierta.value = true })
watch(() => [props.seleccion, codigoDetalle.value] as const, ([id, codigo]) => {
  marcarEstanteria(id)
  if (id !== undefined && (!codigo || escena.value.porCodigo.get(codigo)?.estanteriaId !== id)) {
    codigoDetalle.value = null
    resaltar(-1)
  }
})
watch(()=>props.ocupacion,()=>{ marcarEstanteria(props.seleccion,true); aplicarResaltados(false); pedirCuadro() })
// Eligiendo, la cámara se queda donde la dejó la persona: marcar lo elegido no la mueve.
watch(() => props.resaltados, () => aplicarResaltados(!props.elegir), { deep: true })

onBeforeUnmount(() => {
  // Conservar sólo la pose al volver a 2D. El contexto WebGL se libera como antes.
  if (props.compacta && camara && controles) {
    camaraMovil.value = encuadreManual
      ? { ojo: camara.position.toArray(), mira: controles.target.toArray(), pasillo: pasillo.value }
      : undefined
  }
  cancelAnimationFrame(cuadroPedido)
  cancelAnimationFrame(animacion)
  observador?.disconnect()
  controles?.dispose()
  if (mundo) for (const p of piezas) liberar(p)
  piezas = []
  geometriaCaja.dispose()
  if (renderer) {
    renderer.domElement.removeEventListener('pointerdown', alApoyar)
    renderer.domElement.removeEventListener('pointerup', alSoltar)
    renderer.domElement.removeEventListener('pointermove', alMover)
    renderer.domElement.removeEventListener('pointercancel', alSoltar)
    renderer.dispose()
    renderer.forceContextLoss()
    renderer.domElement.remove()
  }
  renderer = null
  mundo = null
  camara = null
  controles = null
})
</script>

<template>
  <!-- Eligiendo, tocar el 3D no le saca el foco al campo de la pistola. -->
  <div class="vista3d" :class="{ compacta, elegir }" :data-resaltadas="pintadas.join(' ')" @contextmenu="contexto" @mousedown="elegir && $event.preventDefault()">
    <div ref="contenedor" class="lienzo3d" :class="{ oculto: sinWebGL }" />
    <template v-if="!sinWebGL">
      <Teleport v-if="!elegir" :to="busquedaMovil??'body'" :disabled="!busquedaMovil">
      <form class="buscador" :class="{portatil:!!busquedaMovil}" role="search" @submit.prevent="buscarCodigo">
        <label for="b3d-codigo" class="oculto-visual">Ubicación a buscar</label>
        <input id="b3d-codigo" v-model="buscado" class="p-inputtext" placeholder="Escribí o escaneá un código" autocomplete="off" autocapitalize="characters" enterkeyhint="search" />
        <span v-if="noEncontrado" class="no-encontrado" role="status">{{ noEncontrado }}</span>
      </form>
      </Teleport>
      <Teleport :to="opcionesMovil??'body'" :disabled="!opcionesMovil">
      <div class="camaras" :class="{portatil:!!opcionesMovil}" role="group" aria-label="Cámara">
        <button type="button" @click="vistaGeneral">General</button>
        <button type="button" @click="vistaDeArriba">Desde arriba</button>
        <button type="button" :aria-pressed="verParedes" :class="{ apagado: !verParedes }" @click="alternarParedes">{{ verParedes ? 'Ocultar paredes' : 'Ver paredes' }}</button>
        <button type="button" :aria-pressed="automatica" :class="{ apagado: !automatica }" @click="automatica = !automatica">Transparencia automática</button>
        <select :value="pasillo ?? ''" aria-label="Ver un pasillo" @change="verPasillo(($event.target as HTMLSelectElement).value ? Number(($event.target as HTMLSelectElement).value) : null)">
          <option value="">Por pasillo…</option>
          <option v-for="n in pasillos" :key="n" :value="n">Pasillo {{ String(n).padStart(2, '0') }}</option>
        </select>
      </div>
      </Teleport>
      <div v-if="elegida" class="ficha" :class="{inferior:compacta}" role="status">
        <button v-if="compacta" type="button" class="plegar" :aria-expanded="fichaAbierta"
          @touchstart="toqueFicha = $event.touches.length === 1" @touchmove="toqueFicha = false"
          @touchcancel="toqueFicha = false" @touchend="terminarToqueFicha" @click="fichaAbierta=!fichaAbierta">
          {{elegida.titulo}} <i :class="fichaAbierta?'pi pi-angle-down':'pi pi-angle-up'"/>
        </button>
        <strong v-else>{{ elegida.titulo }}</strong>
        <template v-if="!compacta||fichaAbierta">
        <div v-if="compartida" class="caras">
          <button type="button" @click="verCara('A')">Ver desde A</button>
          <button type="button" @click="verCara('B')">Ver desde B</button>
        </div>
        <span v-for="(d, i) in elegida.detalle" :key="i">{{ d }}</span>
        </template>
      </div>
      <p v-if="!compacta" class="ayuda"><template v-if="elegir">Tocá un mueble para abrir su frente, o el piso de una zona o un sector. </template>Arrastrá el fondo para girar, con dos dedos o la rueda para acercar, y con el botón derecho (o tres dedos) para desplazar.</p>
    </template>
    <slot v-else name="sin-webgl" />
  </div>
</template>

<style scoped>
.vista3d { position: relative; width: 100%; height: 100%; }
.lienzo3d { position: absolute; inset: 0; touch-action: none; }
.lienzo3d.oculto { display: none; }
.lienzo3d :deep(canvas) { display: block; width: 100%; height: 100%; }
.buscador { position: absolute; top: .6rem; left: .6rem; display: grid; gap: .3rem; width: min(20rem, calc(100% - 1.2rem)); }
.buscador input { width: 100%; font: inherit; padding: .5rem .7rem; border: 1px solid #cbd5e1; border-radius: 6px; background: #fff; box-shadow: 0 1px 3px #0002; }
.no-encontrado { background: #ffebee; color: #b71c1c; padding: .3rem .55rem; border-radius: 6px; font-size: .88rem; }
.elegir .camaras { max-width: calc(100% - 1.2rem); }
.camaras { position: absolute; top: .6rem; right: .6rem; display: flex; flex-wrap: wrap; justify-content: end; gap: .3rem; max-width: calc(100% - min(21rem, 48%)); }
.caras { display: flex; gap: .4rem; margin: .25rem 0; }
.caras button, .camaras button, .camaras select { font: inherit; font-size: .9rem; padding: .4rem .65rem; border: 1px solid #cbd5e1; border-radius: 6px; background: #fff; color: var(--tinta); cursor: pointer; box-shadow: 0 1px 3px #0002; }
.camaras button:hover { background: #fdf4ec; }
.camaras button.apagado { color: #5d6964; background: #f1efe8; }
.ficha { position: absolute; left: .6rem; bottom: 2.2rem; display: grid; gap: .1rem; padding: .6rem .8rem; background: #fff; border-left: 4px solid #e8873a; border-radius: 6px; box-shadow: 0 2px 8px #0003; font-size: .9rem; max-width: calc(100% - 1.2rem); }
.ficha strong { font-size: 1.25rem; letter-spacing: .02em; }
.ayuda { position: absolute; left: .6rem; right: .6rem; bottom: .3rem; margin: 0; font-size: .78rem; color: #5d6964; text-shadow: 0 0 3px #fff; pointer-events: none; }
.oculto-visual { position: absolute; width: 1px; height: 1px; overflow: hidden; clip: rect(0 0 0 0); }
/* En el celular, el buscador arriba y las cámaras abajo, fuera del dibujo: así no tapan el depósito. */
@media (max-width: 40rem) {
  .vista3d { display: grid; grid-template-rows: auto minmax(0, 1fr) auto; }
  .lienzo3d { position: relative; inset: auto; grid-row: 2; min-height: 0; }
  .buscador { position: static; grid-row: 1; width: auto; padding: .45rem .45rem 0; }
  .camaras { position: static; max-width:none; grid-row: 3; justify-content: start; max-width: none; padding: .45rem; }
  .ficha { bottom: 3.6rem; }
  .ayuda { display: none; }
}
.compacta.vista3d{display:flex;flex-direction:column}
.compacta .lienzo3d{position:relative;inset:auto;min-height:0;flex:1}
.portatil.buscador{position:relative;inset:auto;width:100%;padding:0;min-width:0}
.portatil.buscador input{min-width:0;height:40px;font-size:16px;box-shadow:none}
.portatil .no-encontrado{position:absolute;top:100%;z-index:3}
.portatil.camaras{position:static;display:grid;grid-template-columns:1fr 1fr;max-width:none;justify-content:stretch;padding:.3rem}
.portatil.camaras select{grid-column:1/-1;font-size:16px}
.portatil.camaras>*{min-height:40px}
.ficha.inferior{position:static;flex:none;max-width:none;max-height:max(42px,38%);overflow:auto;overscroll-behavior:contain;touch-action:pan-y;padding:0 .65rem;font-size:.83rem}
.plegar{position:sticky;top:0;touch-action:manipulation;display:flex;justify-content:space-between;align-items:center;min-height:42px;border:0;background:white;color:var(--tinta);font:inherit;font-weight:700;text-align:left}
@media(pointer:coarse){.ayuda{display:none}}
</style>
