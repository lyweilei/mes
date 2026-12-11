import { defineModule } from '@/platform/module/define-module'

// 基础资料页面在 M1 起陆续登记，如 'basedata.material.list': () => import('./pages/MaterialListPage.vue')
export default defineModule({
  code: 'basedata',
  pages: {
    // 开发页只在开发环境登记：Schema 表单 / 表格与物料真实接口联调（FE-005 / FE-006）
    ...(import.meta.env.DEV
      ? { 'basedata.dev.material': () => import('./pages/MaterialDevPage.vue') }
      : {}),
  },
})
