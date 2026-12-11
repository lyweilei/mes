import { defineModule } from '@/platform/module/define-module'

export default defineModule({
  code: 'basedata',
  pages: {
    // 页面 key ↔ 菜单路由约定见 router/dynamic-routes.ts：/basedata/department
    'basedata.department.list': () => import('./pages/DepartmentListPage.vue'),
    'basedata.user.list': () => import('./pages/UserListPage.vue'),
    // 开发页只在开发环境登记：Schema 表单 / 表格与物料真实接口联调（FE-005 / FE-006）
    ...(import.meta.env.DEV
      ? { 'basedata.dev.material': () => import('./pages/MaterialDevPage.vue') }
      : {}),
  },
})
