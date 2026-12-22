import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'
import { fileURLToPath, URL } from 'node:url'

export default defineConfig({
  plugins: [vue()],
  resolve: { alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) } },
  // MORORACK_API: otra API local (por ejemplo, una de prueba con su propia base). Por defecto, la de siempre.
  server: { port: 5174, proxy: { '/api': { target: process.env.MORORACK_API ?? 'http://localhost:5314', changeOrigin: true } } },
})
