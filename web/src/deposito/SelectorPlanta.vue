<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { http, mensajeError } from '@/shared/api/httpClient'
import type { Planta } from './plantas'
const props=defineProps<{ pedidos?:boolean; bloqueado?:boolean }>()
const seleccion=defineModel<string>({required:true})
const plantas=ref<Planta[]>([])
const error=ref('')
onMounted(async()=>{
  try { plantas.value=(await http.get(props.pedidos?'/pedidos/plantas':'/stock/plantas')).data }
  catch(e){error.value=mensajeError(e)}
})
</script>
<template>
  <label v-if="plantas.length>1">Planta
    <select v-model="seleccion" :disabled="bloqueado">
      <option v-if="pedidos" value="">Todas</option>
      <option v-for="p in plantas" :key="p.id" :value="p.id">{{p.establecimiento}} · {{p.nombre}}</option>
    </select>
  </label>
  <small v-if="error" role="alert">{{error}}</small>
</template>
<style scoped>select{font:inherit;max-width:65vw;padding:.4rem;border:1px solid #ccc;border-radius:6px}</style>
