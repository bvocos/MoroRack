import { createRouter, createWebHistory } from 'vue-router'

export default createRouter({
  history: createWebHistory(),
  routes: [
    { path: '/', name: 'inicio', component: () => import('./views/InicioView.vue') },
    { path: '/:resto(.*)*', redirect: '/' },
  ],
})
