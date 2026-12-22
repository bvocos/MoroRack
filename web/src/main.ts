import { createApp } from 'vue'
import PrimeVue from 'primevue/config'
import ToastService from 'primevue/toastservice'
import App from './App.vue'
import router from './router'
import { MoroPreset } from './shared/theme/moro-preset'

import 'primeicons/primeicons.css'
import './style.css'

createApp(App)
  .use(router)
  .use(PrimeVue, {
    theme: { preset: MoroPreset, options: { prefix: 'p', darkModeSelector: false } },
    locale: { emptyMessage: 'Sin opciones', emptySelectionMessage: 'Nada elegido', aria: { close: 'Cerrar', showPassword: 'Mostrar contraseña', hidePassword: 'Ocultar contraseña' } },
  })
  .use(ToastService)
  .mount('#app')
