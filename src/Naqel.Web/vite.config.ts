import { defineConfig } from 'vitest/config'
import vue from '@vitejs/plugin-vue'

// Built into the server's wwwroot, which serves it; `npm run dev` serves it here and sends /api to a running server
export default defineConfig({
  plugins: [vue()],
  build: {
    outDir: '../Naqel.Server/wwwroot',
    emptyOutDir: true,
    // The libraries in a file of their own, which browsers keep across versions of Naqel's own code; Vue, Naive UI
    // and SignalR together are about 180 KB compressed
    rolldownOptions: {
      output: {
        codeSplitting: {
          groups: [{ name: 'libraries', test: /node_modules[\\/]/ }],
        },
      },
    },
    chunkSizeWarningLimit: 700,
  },
  server: {
    proxy: {
      '/api': { target: process.env.NAQEL_SERVER ?? 'http://localhost:5080', ws: true },
    },
  },
  test: {
    environment: 'jsdom',
    include: ['src/**/*.test.ts'],
  },
})
