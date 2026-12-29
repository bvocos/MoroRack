<script setup lang="ts">
// La foto de un producto, de Tienda Nube (sólo la dirección; la imagen la sirve Tienda Nube). No demora a la pistola:
// la dirección se pide después de mostrar lo escaneado, la imagen carga diferida y el botón no toma el foco.
// Sin foto, un ícono. Se agranda al tocarla.
import { onBeforeUnmount, ref, watch } from 'vue'
import Dialog from 'primevue/dialog'
import { fotoDeArticulo } from '@/fotos'

const props = defineProps<{
  /** La dirección, si ya se sabe (en pedidos). null: no tiene. */
  url?: string | null
  /** O el artículo de Dux, y se busca (en Stock). */
  articuloId?: string | null
  /** Para el título al agrandarla. */
  nombre?: string
  /** Más chica, para listas apretadas (el embalaje). */
  chica?: boolean
}>()
const emit = defineEmits<{ cerrada: [] }>()

const src = ref<string | null>(null)
const fallo = ref(false)
const grande = ref(false)
let pedido = 0
let demora: ReturnType<typeof setTimeout> | undefined

watch(() => [props.url, props.articuloId] as const, ([url, articulo]) => {
  fallo.value = false
  clearTimeout(demora)
  const este = ++pedido
  if (url !== undefined || !articulo) { src.value = url ?? null; return }
  src.value = null
  // Primero lo que se escaneó; la foto, después.
  demora = setTimeout(async () => {
    const encontrada = await fotoDeArticulo(articulo)
    if (este === pedido) src.value = encontrada
  }, 0)
}, { immediate: true })
onBeforeUnmount(() => clearTimeout(demora))

function agrandar() { if (src.value && !fallo.value) grande.value = true }
</script>

<template>
  <button type="button" class="foto-producto" :class="{ chica }" tabindex="-1" data-prueba="foto" :data-url="src && !fallo ? src : undefined"
    :aria-label="src && !fallo ? `Agrandar la foto${nombre ? ` de ${nombre}` : ''}` : 'Sin foto'" :disabled="!src || fallo"
    @mousedown.prevent @click="agrandar">
    <img v-if="src && !fallo" :src="src" alt="" loading="lazy" decoding="async" referrerpolicy="no-referrer" @error="fallo = true" />
    <i v-else class="pi pi-image" aria-hidden="true" />
  </button>
  <Dialog v-model:visible="grande" modal dismissableMask :header="nombre || 'Foto'" :style="{ width: '40rem', maxWidth: '96vw' }"
    data-prueba="foto-grande" @hide="emit('cerrada')">
    <img v-if="src" :src="src" :alt="nombre || 'Foto del producto'" class="foto-grande" @click="grande = false" />
  </Dialog>
</template>

<style scoped>
.foto-producto { flex: none; width: 3.5rem; height: 3.5rem; padding: 0; border: 1px solid var(--p-content-border-color, #ddd); border-radius: 6px;
  background: var(--p-content-background, #fff); display: inline-flex; align-items: center; justify-content: center; overflow: hidden; cursor: zoom-in; }
.foto-producto.chica { width: 2.5rem; height: 2.5rem; }
.foto-producto:disabled { cursor: default; color: var(--p-text-muted-color, #999); }
.foto-producto img { width: 100%; height: 100%; object-fit: contain; }
.foto-producto .pi { font-size: 1.4rem; }
.foto-grande { display: block; width: 100%; max-height: 75vh; object-fit: contain; cursor: zoom-out; }
</style>
