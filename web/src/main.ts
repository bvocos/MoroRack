import { createApp } from 'vue'
import PrimeVue from 'primevue/config'
import App from './App.vue'
import router from './router'
import { MoroPreset } from './shared/theme/moro-preset'

import 'primeicons/primeicons.css'
import './style.css'

createApp(App)
  .use(router)
  .use(PrimeVue, { theme: { preset: MoroPreset, options: { prefix: 'p', darkModeSelector: false } } })
  .mount('#app')
