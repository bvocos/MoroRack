import { createRouter, createWebHistory } from 'vue-router'
import { desvio, type Requisito } from './acceso'
import { sesion } from './sesion'
import { vigilarVersiones } from './version'

declare module 'vue-router' {
  interface RouteMeta extends Requisito { titulo?: string; /** Usa todo el ancho de la pantalla (plano, 3D). */ ancho?: boolean }
}

const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: '/ingresar', component: () => import('./views/IngresarView.vue'), meta: { publica: true, titulo: 'Ingresar' } },
    { path: '/mi-password', component: () => import('./views/MiPasswordView.vue'), meta: { titulo: 'Cambiar contraseña' } },
    { path: '/', component: () => import('./views/InicioView.vue'), meta: { titulo: 'Inicio' } },
    { path: '/productos', component: () => import('./views/ProductosView.vue'), meta: { titulo: 'Productos', permiso: 'productos.ver' } },
    { path: '/stock', component: () => import('./views/StockView.vue'), meta: { titulo: 'Stock', permiso: 'stock.ver' } },
    { path: '/local/nunca-exhibidos', component: () => import('./views/NuncaExhibidosView.vue'), meta: { titulo: 'Nunca se exhibieron', permiso: 'stock.ver' } },
    { path: '/local', component: () => import('./views/LocalView.vue'), meta: { titulo: 'Local', permiso: 'stock.ver' } },
    { path: '/stock/comparacion', component: () => import('./views/ComparacionView.vue'), meta: { titulo: 'Comparación con Dux', permiso: 'stock.ver' } },
    { path: '/pedidos', component: () => import('./views/PedidosView.vue'), meta: { titulo: 'Pedidos', permiso: 'pedidos.ver' } },
    { path: '/pedidos/:id', component: () => import('./views/PedidoView.vue'), meta: { titulo: 'Pedido', permiso: 'pedidos.ver' } },
    { path: '/deposito', component: () => import('./views/DepositoView.vue'), meta: { titulo: 'Plano del depósito', permiso: 'deposito.ver', ancho: true } },
    { path: '/deposito/etiquetas', component: () => import('./views/EtiquetasView.vue'), meta: { titulo: 'Etiquetas de ubicación', permiso: 'deposito.etiquetas', ancho: true } },
    { path: '/dux', component: () => import('./views/DuxView.vue'), meta: { titulo: 'Conexión con Dux', soloAdministrador: true } },
    { path: '/tienda-nube', component: () => import('./views/TiendaNubeView.vue'), meta: { titulo: 'Conexión con Tienda Nube', soloAdministrador: true } },
    { path: '/usuarios', component: () => import('./views/UsuariosView.vue'), meta: { titulo: 'Usuarios', soloAdministrador: true } },
    { path: '/auditoria', component: () => import('./views/AuditoriaView.vue'), meta: { titulo: 'Auditoría', permiso: 'auditoria.ver' } },
    { path: '/:resto(.*)*', redirect: '/' },
  ],
})

router.beforeEach(async (to) => {
  if (!sesion.estado.revisada) await sesion.revisar()
  return desvio(to.path, to.meta, sesion.estado.persona) ?? true
})
vigilarVersiones(router)
router.afterEach((to) => { document.title = to.meta.titulo ? `${to.meta.titulo} · MoroRack` : 'MoroRack' })

export default router
