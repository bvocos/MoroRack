import { definePreset } from '@primevue/themes'
import Aura from '@primevue/themes/aura'

// Naranja de caja y etiqueta de depósito.
export const MoroPreset = definePreset(Aura, {
  semantic: {
    primary: {
      50: '#fdf4ec', 100: '#fae5d2', 200: '#f4c9a4', 300: '#eea96f', 400: '#e8873a', 500: '#d16f21',
      600: '#b05a17', 700: '#8c4715', 800: '#6f3a16', 900: '#5a3115', 950: '#321808',
    },
    // El tono 600: texto blanco legible sobre los botones.
    colorScheme: {
      light: { primary: { color: '{primary.600}', contrastColor: '#ffffff', hoverColor: '{primary.700}', activeColor: '{primary.800}' } },
    },
  },
})
