import { defineConfig } from 'vitest/config'

export default defineConfig({
  test: {
    include: ['src/**/*.spec.ts'],
    coverage: {
      provider: 'v8',
      include: ['src/**/*.ts'],
      exclude: ['src/**/*.spec.ts', 'src/index.ts'],
      // 07 规范 §10：packages/shared 行覆盖率 ≥ 80%
      thresholds: { lines: 80 },
    },
  },
})
