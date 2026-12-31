import { fileURLToPath, URL } from 'node:url'

import tailwindcss from '@tailwindcss/vite'
import vue from '@vitejs/plugin-vue'
import { searchForWorkspaceRoot } from 'vite'
import { defineConfig } from 'vitest/config'

export default defineConfig({
  plugins: [vue(), tailwindcss()],
  resolve: {
    alias: {
      '@': fileURLToPath(new URL('./src', import.meta.url)),
      // 契约样例（docs/contracts/samples）：开发页与测试用作模拟数据（FE-005）
      '@contracts': fileURLToPath(new URL('../../../docs/contracts/samples', import.meta.url)),
    },
  },
  server: {
    port: 5173,
    // 允许读取工作区之外的契约样例
    fs: {
      allow: [
        searchForWorkspaceRoot(process.cwd()),
        fileURLToPath(new URL('../../../docs/contracts/samples', import.meta.url)),
      ],
    },
    // 后端经 YARP 网关对外，开发时统一代理到网关
    proxy: {
      // ws：消息中心的 SignalR 连接（/api/kernel/messages/hub）
      '/api': { target: 'http://localhost:5000', changeOrigin: true, ws: true },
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
    // 外壳页面会（异步）带进打印设计器等较重的页面，Tailwind 样式首次转换要几秒，默认 5 秒不够
    testTimeout: 20000,
    coverage: {
      provider: 'v8',
      // 07 规范 §10：platform/schema-form、platform/schema-table 行覆盖率 ≥ 80%（页面不设硬指标）
      include: ['src/platform/schema-form/**', 'src/platform/schema-table/**'],
      exclude: ['src/**/*.spec.ts'],
      thresholds: { lines: 80 },
    },
    server: {
      deps: { inline: ['element-plus', 'vxe-table'] },
    },
  },
})
