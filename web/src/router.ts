import { createRouter, createWebHistory } from 'vue-router'
import { desvio, type Requisito } from './acceso'
import { sesion } from './sesion'

declare module 'vue-router' {
  interface RouteMeta extends Requisito { titulo?: string }
}

const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: '/ingresar', component: () => import('./views/IngresarView.vue'), meta: { publica: true, titulo: 'Ingresar' } },
    { path: '/mi-password', component: () => import('./views/MiPasswordView.vue'), meta: { titulo: 'Cambiar contraseña' } },
    { path: '/', component: () => import('./views/InicioView.vue'), meta: { titulo: 'Inicio' } },
    { path: '/productos', component: () => import('./views/ProductosView.vue'), meta: { titulo: 'Productos', permiso: 'productos.ver' } },
    { path: '/dux', component: () => import('./views/DuxView.vue'), meta: { titulo: 'Conexión con Dux', soloAdministrador: true } },
    { path: '/usuarios', component: () => import('./views/UsuariosView.vue'), meta: { titulo: 'Usuarios', soloAdministrador: true } },
    { path: '/auditoria', component: () => import('./views/AuditoriaView.vue'), meta: { titulo: 'Auditoría', permiso: 'auditoria.ver' } },
    { path: '/:resto(.*)*', redirect: '/' },
  ],
})

router.beforeEach(async (to) => {
  if (!sesion.estado.revisada) await sesion.revisar()
  return desvio(to.path, to.meta, sesion.estado.persona) ?? true
})
router.afterEach((to) => { document.title = to.meta.titulo ? `${to.meta.titulo} · MoroRack` : 'MoroRack' })

export default router
