import { defineModule } from '@/platform/module/define-module'

export default defineModule({
  code: 'kernel',
  pages: {
    'kernel.workbench.home': () => import('./pages/WorkbenchHomePage.vue'),
    // 开发页只在开发环境登记，生产构建不包含（路由见 router/index.ts 的 DEV_PAGE_KEY）
    ...(import.meta.env.DEV
      ? {
          'kernel.dev.schema_form': () => import('./pages/SchemaFormDemoPage.vue'),
          'kernel.dev.schema_table': () => import('./pages/SchemaTableDemoPage.vue'),
        }
      : {}),
  },
})
