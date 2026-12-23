import { defineConfig, devices } from '@playwright/test'
import { BASE } from './e2e/entorno'

// WebGL sin placa de video en la CI (SwiftShader); en Windows, la placa de la máquina.
const argumentos = process.platform === 'win32'
  ? ['--enable-gpu', '--ignore-gpu-blocklist', '--use-angle=d3d11']
  : ['--use-angle=swiftshader', '--enable-unsafe-swiftshader']

/**
 * Pruebas de pantalla contra una API, una base (en postgres-pruebas), un Dux y un Tienda Nube falsos que arma e2e/preparar.ts. De a una
 * por vez: comparten el plano, que es uno solo. E2E_CANAL=msedge usa el Edge instalado en lugar del Chromium de Playwright.
 */
export default defineConfig({
  testDir: './e2e',
  globalSetup: './e2e/preparar.ts',
  workers: 1,
  fullyParallel: false,
  forbidOnly: !!process.env.CI,
  timeout: 60_000,
  expect: { timeout: 10_000 },
  reporter: process.env.CI ? [['github'], ['list']] : 'list',
  outputDir: 'test-results',
  use: {
    baseURL: BASE,
    locale: 'es-AR',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    channel: process.env.E2E_CANAL || undefined,
    launchOptions: { args: argumentos },
  },
  projects: [
    { name: 'computadora', use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 }, channel: process.env.E2E_CANAL || undefined } },
    { name: 'tablet', testMatch: /dispositivos(-\w+)?\.spec\.ts/, use: { viewport: { width: 820, height: 1180 }, deviceScaleFactor: 2, isMobile: true, hasTouch: true } },
    { name: 'celular', testMatch: /dispositivos(-\w+)?\.spec\.ts/, use: { viewport: { width: 390, height: 844 }, deviceScaleFactor: 3, isMobile: true, hasTouch: true } },
  ],
})
