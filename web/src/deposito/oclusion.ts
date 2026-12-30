import { Box3, InstancedBufferAttribute, InstancedMesh, Matrix4, MeshLambertMaterial, Ray, Vector3, type PerspectiveCamera } from 'three'
import type { Estanteria } from './modelo'

export function primerVisible<T>(hits:T[],ocultos:Set<string>,identificar:(hit:T)=>string|undefined) {
  return hits.find(h=>{
    const id=identificar(h)
    return !id || !ocultos.has(id)
  }) ?? hits[0]
}

export function volumen(e: Estanteria) {
  const centro = new Vector3(e.x,e.alto/2,e.y)
  const mitad = new Vector3(e.ancho,e.alto,e.profundidad).multiplyScalar(.5)
  const caja = new Box3(mitad.clone().negate(),mitad)
  const local = new Matrix4().makeRotationY(-e.rotacion*Math.PI/180).setPosition(centro).invert()
  return { id:e.id, centro, radio:mitad.length(), caja, local, alpha:1, ultimo:-Infinity }
}
type Volumen = ReturnType<typeof volumen>
const muestras = [[0,0],[1,0],[-1,0],[0,1],[0,-1],[1,1],[1,-1],[-1,1],[-1,-1]] as const

export function oclusion(volumenes:Volumen[]) {
  const origen = new Vector3(), punto = new Vector3(), fin = new Vector3(), eje = new Vector3()
  const rayo = new Ray()
  const ocultos = new Set<string>()
  let previo = 0
  function actualizar(c:PerspectiveCamera, objetivo:Vector3, seleccion:string|null|undefined, activa:boolean,
    ahora:number, aplicar:(id:string,alpha:number)=>void) {
    const paso = Math.min(40,Math.max(0,ahora-previo))/210
    previo = ahora
    const distancia = c.position.distanceTo(objetivo)
    const radio = distancia*Math.tan(c.fov*Math.PI/360)*.16*Math.min(1,c.aspect)
    eje.subVectors(objetivo,c.position).normalize()
    let animar = false
    for (const v of volumenes) {
      let tapa = false
      const delta = punto.subVectors(v.centro,c.position)
      const avance = delta.dot(eje)
      if (activa && avance+v.radio>0 && avance-v.radio<distancia &&
          delta.lengthSq()-avance*avance <= (v.radio+radio*1.5)**2) {
        origen.copy(c.position).applyMatrix4(v.local)
        fin.copy(objetivo).applyMatrix4(v.local)
        tapa = v.caja.containsPoint(origen)
        if (!tapa && v.id!==seleccion && !v.caja.containsPoint(fin)) {
          let impactos=0
          for (const [x,y] of muestras) {
            fin.set(x*radio,y*radio,0).applyQuaternion(c.quaternion).add(objetivo).applyMatrix4(v.local)
            rayo.origin.copy(origen)
            rayo.direction.subVectors(fin,origen).normalize()
            if (rayo.intersectBox(v.caja,punto) && origen.distanceToSquared(punto)<origen.distanceToSquared(fin)
                && ((!x&&!y) || ++impactos>=2)) { tapa=true; break }
          }
        }
      }
      if (!activa) v.ultimo=-Infinity
      else if (tapa) v.ultimo=ahora
      const mantener = activa && ahora-v.ultimo<120
      const meta = mantener ? .13 : 1
      if (v.alpha!==meta) {
        v.alpha = !activa ? 1 : v.alpha + Math.sign(meta-v.alpha)*Math.min(paso,Math.abs(meta-v.alpha))
        aplicar(v.id,v.alpha)
        if (v.alpha<.55) ocultos.add(v.id)
        else ocultos.delete(v.id)
      }
      if (v.alpha!==meta || (mantener && !tapa)) animar=true
    }
    return animar
  }
  function mover(indice:number, nuevo:Volumen) {
    const anterior=volumenes[indice]!
    nuevo.alpha=anterior.alpha
    nuevo.ultimo=anterior.ultimo
    volumenes[indice]=nuevo
  }
  return { actualizar, ocultos, mover }
}

// Dos pasadas instanciadas comparten matrices y colores. Solo la opaca escribe profundidad.
export function capas(m:InstancedMesh, ids:string[]) {
  m.geometry=m.geometry.clone()
  const alpha=new InstancedBufferAttribute(new Float32Array(ids.length).fill(1),1)
  m.geometry.setAttribute('visibilidad',alpha)
  const indices=new Map<string,number[]>()
  ids.forEach((id,i)=>{
    if (!indices.has(id)) indices.set(id,[])
    indices.get(id)!.push(i)
  })
  function configurar(material:MeshLambertMaterial, velo:boolean) {
    material.customProgramCacheKey=()=>velo?'velo':'solido'
    // Un único valor por instancia. Interpolar 1.0 puede producir 0.99999 y descartar
    // fragmentos opacos en GPU móviles. Ambas pasadas deben decidir igual.
    material.onBeforeCompile=programa=>{
      programa.vertexShader='attribute float visibilidad; flat out highp float intensidad;\n'+programa.vertexShader
        .replace('#include <begin_vertex>','#include <begin_vertex>\n intensidad=visibilidad;')
      programa.fragmentShader='flat in highp float intensidad;\n'+programa.fragmentShader.replace('#include <opaque_fragment>',
        (velo?'if(intensidad>=0.9999) discard; diffuseColor.a=intensidad;':'if(intensidad<0.9999) discard;')+'\n#include <opaque_fragment>')
    }
  }
  configurar(m.material as MeshLambertMaterial,false)
  const material=new MeshLambertMaterial({transparent:true,depthWrite:false})
  configurar(material,true)
  // Conservamos los índices originales para el raycaster. El velo usa sólo
  // el prefijo activo de sus buffers y mantiene el orden de mezcla original.
  const velo=new InstancedMesh(m.geometry.clone(),material,ids.length)
  const opacidad=velo.geometry.getAttribute('visibilidad') as InstancedBufferAttribute
  if (m.instanceColor) velo.instanceColor=new InstancedBufferAttribute(new Float32Array(ids.length*3),3)
  velo.count=0
  velo.frustumCulled=false
  velo.renderOrder=2
  velo.visible=false
  const activos=new Set<string>()
  const orden:number[]=[]
  let reordenar=false, cambiaAlpha=false
  let versionMatriz=-1, versionColor=-1

  function aplicar(id:string,a:number) {
    const grupo=indices.get(id)
    if (!grupo) return
    for(const i of grupo) alpha.setX(i,a)
    cambiaAlpha=true
    const atenuado=alpha.getX(grupo[0]!)<.9999
    if (atenuado===activos.has(id)) return
    if (atenuado) activos.add(id)
    else activos.delete(id)
    reordenar=true
    velo.visible=activos.size>0
  }

  function actualizar(destino:InstancedBufferAttribute, origen:InstancedBufferAttribute) {
    for(let i=0;i<orden.length;i++) destino.copyAt(i,origen,orden[i]!)
    destino.clearUpdateRanges()
    destino.addUpdateRange(0,orden.length*destino.itemSize)
    destino.needsUpdate=true
  }

  // Una sincronización por cuadro, aunque cambien varios muebles a la vez.
  function sincronizar() {
    if (cambiaAlpha) alpha.needsUpdate=true
    if (reordenar) {
      orden.length=0
      for(const id of activos) for(const i of indices.get(id)!) orden.push(i)
      orden.sort((a,b)=>a-b)
      velo.count=orden.length
    }
    if (velo.count) {
      if (cambiaAlpha) actualizar(opacidad,alpha)
      if (reordenar || versionMatriz!==m.instanceMatrix.version) {
        actualizar(velo.instanceMatrix,m.instanceMatrix)
        versionMatriz=m.instanceMatrix.version
      }
      if (m.instanceColor && velo.instanceColor && (reordenar || versionColor!==m.instanceColor.version)) {
        actualizar(velo.instanceColor,m.instanceColor)
        versionColor=m.instanceColor.version
      }
    }
    reordenar=false
    cambiaAlpha=false
  }
  return {velo,aplicar,sincronizar}
}
