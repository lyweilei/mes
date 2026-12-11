import { defineModule } from '@/platform/module/define-module'

export default defineModule({
  code: 'kernel',
  pages: {
    'kernel.workbench.home': () => import('./pages/WorkbenchHomePage.vue'),
    // 字段管理（FE-008）暂作开发页 /dev/kernel/field_manage；正式页面 key 为 kernel.field.list（路由 /kernel/field），待后端声明菜单后装配（FE-101 已就绪动态路由）
    // 开发页只在开发环境登记，生产构建不包含（路由见 router/index.ts 的 DEV_PAGE_KEY）
    ...(import.meta.env.DEV
      ? {
          'kernel.dev.field_manage': () => import('./pages/FieldManagePage.vue'),
          'kernel.dev.schema_form': () => import('./pages/SchemaFormDemoPage.vue'),
          'kernel.dev.schema_table': () => import('./pages/SchemaTableDemoPage.vue'),
        }
      : {}),
  },
})
