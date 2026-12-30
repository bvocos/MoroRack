/// <reference types="vitest/config" />
import { defineConfig, loadEnv } from 'vite'
import vue from '@vitejs/plugin-vue'
import { configDefaults } from 'vitest/config'
import { fileURLToPath, URL } from 'node:url'

export default defineConfig(({ mode }) => ({
  plugins: [vue()],
  // El motor sigue detrás del import dinámico y puede conservarse en caché al editar el visor.
  build: {
    rollupOptions: {
      output: {
        manualChunks(id) {
          if (id.includes('/node_modules/three/')) return 'motor3d'
        },
      },
    },
  },
  resolve: { alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) } },
  // MORORACK_API: otra API local (por ejemplo, una de prueba con su propia base). Por defecto, la de siempre.
  server: { port: 5174, proxy: { '/api': { target: loadEnv(mode, process.cwd(), 'MORORACK_').MORORACK_API ?? 'http://localhost:5314', changeOrigin: true } } },
  // Las pruebas de pantalla (e2e) son de Playwright: corren con «npm run test:e2e».
  test: { exclude: [...configDefaults.exclude, 'e2e/**'] },
}))
