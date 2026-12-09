import { fileURLToPath, URL } from 'node:url'

import vue from '@vitejs/plugin-vue'
import { defineConfig } from 'vitest/config'

export default defineConfig({
  plugins: [vue()],
  resolve: {
    alias: {
      '@': fileURLToPath(new URL('./src', import.meta.url)),
    },
  },
  server: {
    port: 5173,
    // 后端经 YARP 网关对外，开发时统一代理到网关
    proxy: {
      '/api': { target: 'http://localhost:5000', changeOrigin: true },
    },
  },
  build: {
    // Element Plus / vxe-table 为全量注册，单独成块后仍约 1 MB；按需引入留待页面增多后评估
    chunkSizeWarningLimit: 1100,
    rolldownOptions: {
      output: {
        // 第三方 UI 库单独成块，业务发版时浏览器缓存仍然有效
        codeSplitting: {
          groups: [
            { name: 'vendor-element-plus', test: /node_modules[\\/].*element-plus/ },
            { name: 'vendor-vxe', test: /node_modules[\\/].*(vxe-|xe-utils)/ },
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
    server: {
      deps: { inline: ['element-plus', 'vxe-table'] },
    },
  },
})
