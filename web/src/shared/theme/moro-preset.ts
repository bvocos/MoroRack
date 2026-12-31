import { definePreset } from '@primevue/themes'
import Aura from '@primevue/themes/aura'

// Los tonos coinciden con las variables de src/style.css (--color-acento, --color-acento-texto, --radio-*): si cambia uno, cambian los dos.
// Naranja de caja y etiqueta de depósito.
export const MoroPreset = definePreset(Aura, {
  primitive: {
    // Los bordes de --radio-chico, --radio y --radio-grande.
    borderRadius: { none: '0', xs: '2px', sm: '4px', md: '6px', lg: '8px', xl: '12px' },
  },
  semantic: {
    primary: {
      50: '#fdf4ec', 100: '#fae5d2', 200: '#f4c9a4', 300: '#eea96f', 400: '#e8873a', 500: '#d16f21',
      600: '#b05a17', 700: '#8c4715', 800: '#6f3a16', 900: '#5a3115', 950: '#321808',
    },
    // El foco se ve siempre: 2 px del naranja oscuro, separado del control.
    focusRing: { width: '2px', style: 'solid', color: '{primary.700}', offset: '2px' },
    // El tono 600: texto blanco legible sobre los botones.
    colorScheme: {
      light: { primary: { color: '{primary.600}', contrastColor: '#ffffff', hoverColor: '{primary.700}', activeColor: '{primary.800}' } },
    },
  },
})
