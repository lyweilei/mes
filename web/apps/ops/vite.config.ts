import { fileURLToPath, URL } from 'node:url'

import tailwindcss from '@tailwindcss/vite'
import vue from '@vitejs/plugin-vue'
import { defineConfig } from 'vitest/config'

export default defineConfig({
  plugins: [vue(), tailwindcss()],
  resolve: {
    alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) },
  },
  server: {
    // 与后台端（5173）、微信端（5174）错开；运营后台走网关的 /ops-api 入口，不用 /api
    port: 5175,
    proxy: { '/ops-api': { target: 'http://localhost:5000', changeOrigin: true } },
  },
  build: {
    chunkSizeWarningLimit: 1100,
    rolldownOptions: {
      output: {
        codeSplitting: {
          groups: [
            { name: 'vendor-element-plus', test: /node_modules[\\/].*element-plus/ },
            {
              name: 'vendor-vue',
              test: /node_modules[\\/].*(@vue|vue-router|vue-i18n|@intlify|pinia)/,
            },
          ],
        },
      },
    },
  },
  test: {
    environment: 'jsdom',
    include: ['src/**/*.spec.ts'],
    server: { deps: { inline: ['element-plus'] } },
  },
})
