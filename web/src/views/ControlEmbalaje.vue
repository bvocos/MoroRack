<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import Button from 'primevue/button'
import FotoProducto from './FotoProducto.vue'
import { nombreLinea, type DetallePedido } from '@/pedidos'
import { sesion } from '@/sesion'
import { leerCantidad, verCantidad } from '@/stock'
import { code128, rectangulosDe, SILENCIO } from '@/deposito/code128'
import { elegirModulo, FORMATO_ROLLO } from '@/deposito/etiquetas'

const props=defineProps<{pedido:DetallePedido;bloqueado:boolean;fotos?:Record<string,string>}>()
const seleccionado=defineModel<string>({required:true})
const emitir=defineEmits<{accion:[accion:string, datos?:Record<string,unknown>]}>()
const estado=computed(()=>props.pedido.embalaje!)
const bulto=computed(()=>estado.value.bultos.find(b=>b.codigo===seleccionado.value)??estado.value.bultos[0]!)
const lineas=computed(()=>props.pedido.lineas.filter(l=>l.retirado>0))
const faltan=computed(()=>lineas.value.reduce((n,l)=>n+Math.round((l.retirado-l.controlado)*1000),0)/1000)
const autorizado=sesion.puede('pedidos.resolvercontrol')
const cerrado=computed(()=>props.pedido.estado==='Controlado')
const lineaId=ref('')
const cantidad=ref('')
const nota=ref('')
const codigo=computed(()=>code128(bulto.value.codigo))
const modulo=computed(()=>elegirModulo([bulto.value.codigo],FORMATO_ROLLO.ancho)!)
function imprimir(){
  const pagina=document.createElement('style')
  pagina.textContent=`@page {size:${FORMATO_ROLLO.ancho}mm ${FORMATO_ROLLO.alto}mm;margin:0}`
  document.head.appendChild(pagina)
  try {window.print()} finally {pagina.remove()}
}
const fecha=(valor:string)=>new Date(valor).toLocaleString('es-AR')
watch([seleccionado,()=>estado.value.version],()=>{lineaId.value='';cantidad.value='';nota.value=''})
</script>

<template>
  <section class="embalaje">
    <strong>{{cerrado?'Embalado · Pendiente de despacho':'Embalaje · Faltan '+verCantidad(faltan)+' unidades'}}</strong>
    <small v-if="estado.version">Inicio {{fecha(estado.inicio)}} · {{estado.operario}} · {{fecha(estado.actualizado)}}</small>
    <div class="fila">
      <select v-model="seleccionado" aria-label="Bulto activo" :disabled="bloqueado">
        <option v-for="(b,i) in estado.bultos" :key="b.codigo" :value="b.codigo">Bulto {{i+1}} · {{b.codigo}}</option>
      </select>
      <Button v-if="Object.keys(bulto.contenido).length" label="Etiqueta" icon="pi pi-print" size="small" text @click="imprimir"/>
    </div>
    <div class="contenido">
      <div v-for="l in lineas" :key="l.id" class="linea-control">
        <FotoProducto :url="fotos?.[l.id] ?? null" :nombre="nombreLinea(l)" chica />
        <div>
          <b>{{nombreLinea(l)}}</b>
          <small>En este bulto {{verCantidad(bulto.contenido[l.id]??0)}} · Total controlado {{verCantidad(l.controlado)}} de {{verCantidad(l.retirado)}} retiradas</small>
        </div>
      </div>
    </div>
    <template v-if="!cerrado">
      <Button v-if="estado.pausado" label="Reanudar embalaje" :disabled="bloqueado" @click="emitir('accion','continuar')"/>
      <template v-else>
        <div class="fila">
          <Button label="Nuevo bulto" size="small" outlined :disabled="bloqueado||!faltan||estado.bultos.some(b=>!Object.keys(b.contenido).length)" @click="emitir('accion','nuevo')"/>
          <Button v-if="estado.bultos.length>1 && !Object.keys(bulto.contenido).length" label="Quitar vacío" text size="small" :disabled="bloqueado" @click="emitir('accion','eliminar')"/>
          <Button label="Pausar" size="small" text :disabled="bloqueado" @click="emitir('accion','pausar')"/>
          <Button label="Finalizar embalaje" size="small" :disabled="bloqueado||faltan!==0||!!estado.incidencias.length||estado.bultos.some(b=>!Object.keys(b.contenido).length)" @click="emitir('accion','finalizar')"/>
        </div>
        <details v-if="autorizado">
          <summary>Control manual autorizado</summary>
          <div class="fila">
            <select v-model="lineaId" aria-label="Producto y variante">
              <option value="">Elegí producto y variante</option>
              <option v-for="l in lineas" :key="l.id" :value="l.id">{{l.articulo?.codigo}} {{l.articulo?.talle}} {{l.articulo?.color}} · {{l.nombre}} · {{l.variante}}</option>
            </select>
            <input v-model="cantidad" aria-label="Cantidad a controlar" inputmode="decimal" placeholder="Cantidad"/>
            <Button label="Confirmar cantidad" size="small" :disabled="bloqueado||!lineaId||!leerCantidad(cantidad)" @click="emitir('accion','manual',{lineaId,cantidad:leerCantidad(cantidad)})"/>
            <Button label="Quitar del bulto" text size="small" :disabled="bloqueado||!bulto.contenido[lineaId]||!leerCantidad(cantidad)" @click="emitir('accion','quitar',{lineaId,cantidad:leerCantidad(cantidad)})"/>
          </div>
        </details>
        <p v-for="i in estado.incidencias" :key="i" role="alert">{{i}}</p>
        <details :open="!!estado.incidencias.length">
          <summary>{{estado.incidencias.length?'Incidencias pendientes de resolución':'Informar faltante o incidencia'}}</summary>
          <div class="fila">
            <input v-model="nota" maxlength="300" placeholder="Incidencia o solución aplicada" aria-label="Nota de embalaje"/>
            <Button label="Informar" text size="small" :disabled="bloqueado||!nota.trim()" @click="emitir('accion','incidencia',{nota})"/>
            <Button v-if="autorizado && estado.incidencias.length" label="Resolver incidencias" size="small" :disabled="bloqueado||!nota.trim()" @click="emitir('accion','resolver',{nota})"/>
          </div>
        </details>
      </template>
    </template>
    <Teleport to="body">
      <div class="etiqueta-bulto">
        <strong>Pedido #{{pedido.numero}} · Bulto {{estado.bultos.indexOf(bulto)+1}}</strong>
        <svg :width="(codigo.modulos+2*SILENCIO)*modulo+'mm'" height="20mm" :viewBox="'0 0 '+(codigo.modulos+2*SILENCIO)+' 1'" preserveAspectRatio="none">
          <rect v-for="(r,i) in rectangulosDe(codigo)" :key="i" :x="r.x" :width="r.ancho" height="1"/>
        </svg>
        <b>{{bulto.codigo}}</b>
      </div>
    </Teleport>
  </section>
</template>

<style scoped>
.embalaje {display:grid;gap:.6rem;min-width:0;background:white;padding:.8rem;border:1px solid var(--linea);border-radius:8px}
.fila {display:flex;gap:.4rem;flex-wrap:wrap;align-items:center}
.contenido {max-height:20vh;overflow:auto}
.linea-control {display:flex;gap:.5rem;align-items:center}
small {display:block;color:var(--suave)}
select,input {font:inherit;max-width:100%;min-width:0;padding:.55rem;border:1px solid var(--linea);border-radius:6px}
summary {cursor:pointer;padding:.4rem 0}
[role=alert] {color:#9d3c0a;margin:0}
.etiqueta-bulto {display:none}
@media print {
  :global(body:has(.etiqueta-bulto) > :not(.etiqueta-bulto)) {display:none!important}
  .etiqueta-bulto {display:flex;width:100mm;height:50mm;background:white;color:black;flex-direction:column;align-items:center;justify-content:space-evenly}
}
</style>
