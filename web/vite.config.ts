import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// The dev server forwards /api calls to the ASP.NET Core API, so no CORS setup is needed.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: { '/api': 'http://localhost:5076' },
  },
})
