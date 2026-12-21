import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

// In development the dashboard proxies API calls to the control plane,
// so the browser only ever talks to one origin (no CORS setup needed).
const apiTarget = process.env.CROSSLAB_API_URL ?? 'http://localhost:5080'

export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    port: 5173,
    proxy: {
      // ws: the live browser viewer is a WebSocket under /api, and Playwright runs under /pw.
      '/api': { target: apiTarget, ws: true },
      '/pw': { target: apiTarget, ws: true },
      '/wd': apiTarget,
      '/health': apiTarget,
      '/openapi': apiTarget,
    },
  },
})
