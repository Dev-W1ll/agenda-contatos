import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'

// Em dev, o Vite encaminha /api para a API .NET (porta 5080, definida em launchSettings.json).
// Em Docker, quem faz isso é o nginx (ver nginx.conf). Assim o front nunca precisa de CORS.
export default defineConfig({
  plugins: [vue()],
  server: {
    port: 5173,
    proxy: { '/api': 'http://localhost:5080' }
  }
})
