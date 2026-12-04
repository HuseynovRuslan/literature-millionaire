import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    port: 5173,
    strictPort: true,
    proxy: {
      // Forward /api/* (including SignalR WebSockets at /api/hubs/game) to the ASP.NET Core backend during development.
      '/api': {
        target: 'http://localhost:5169',
        changeOrigin: true,
        ws: true,
      },
      '/uploads': {
        target: 'http://localhost:5169',
        changeOrigin: true,
      },
    },
  },
})
