import { defineModule } from '@/platform/module/define-module'

export default defineModule({
  code: 'kernel',
  pages: {
    // 角色与权限（FE-104）：菜单路由 /kernel/role
    'kernel.role.list': () => import('./pages/RoleManagePage.vue'),
    // 操作日志（FE-106）：菜单路由 /kernel/audit
    'kernel.audit.list': () => import('./pages/AuditLogPage.vue'),
    // 编码规则配置（FE-105）：菜单路由 /kernel/numbering，由后端 KernelMenus 声明
    'kernel.numbering.list': () => import('./pages/NumberingRulePage.vue'),
    // 审批流配置（FE-205）：菜单路由 /kernel/approval，由后端 KernelMenus 声明
    'kernel.approval.list': () => import('./pages/ApprovalFlowPage.vue'),
    // 审批办理（FE-206）：菜单路由 /kernel/approval-center
    'kernel.approval_center.list': () => import('./pages/ApprovalCenterPage.vue'),
    // 异常流程处理（FE-207）：菜单路由 /kernel/approval-exception，需 kernel.approval.manage
    'kernel.approval_exception.list': () => import('./pages/ApprovalExceptionPage.vue'),
    // 通知规则配置（FE-204）：菜单路由 /kernel/notification-rule，需 kernel.notification_rule.view
    'kernel.notification_rule.list': () => import('./pages/NotificationRulePage.vue'),
    // 打印模板设计（FE-301）：菜单路由 /kernel/print-template，需 kernel.print_template.manage
    'kernel.print_template.list': () => import('./pages/PrintTemplatePage.vue'),
    // 租户数据导出（FE-405）：菜单路由 /kernel/tenant-export，需 kernel.tenant_export.manage
    'kernel.tenant_export.list': () => import('./pages/TenantExportPage.vue'),
    'kernel.workbench.home': () => import('./pages/WorkbenchHomePage.vue'),
    // 字段管理（FE-008、FE-108）：菜单路由 /kernel/field
    'kernel.field.list': () => import('./pages/FieldManagePage.vue'),
    // 表单设计（FE-108）：菜单路由 /kernel/form
    'kernel.form.list': () => import('./pages/FormDesignPage.vue'),
    // 开发页只在开发环境登记，生产构建不包含（路由见 router/index.ts 的 DEV_PAGE_KEY）
    ...(import.meta.env.DEV
      ? {
          'kernel.dev.schema_form': () => import('./pages/SchemaFormDemoPage.vue'),
          'kernel.dev.schema_table': () => import('./pages/SchemaTableDemoPage.vue'),
          'kernel.dev.formula_editor': () => import('./pages/FormulaEditorDemoPage.vue'),
        }
      : {}),
  },
})
