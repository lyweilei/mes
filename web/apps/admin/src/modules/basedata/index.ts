import { defineModule } from '@/platform/module/define-module'

export default defineModule({
  code: 'basedata',
  pages: {
    // 页面 key ↔ 菜单路由约定见 router/dynamic-routes.ts：/basedata/department
    'basedata.department.list': () => import('./pages/DepartmentListPage.vue'),
    'basedata.user.list': () => import('./pages/UserListPage.vue'),
    // FE-110：路由 /basedata/unit、/basedata/material-category、/basedata/material
    'basedata.unit.list': () => import('./pages/UnitListPage.vue'),
    'basedata.material_category.list': () => import('./pages/MaterialCategoryListPage.vue'),
    'basedata.material.list': () => import('./pages/MaterialListPage.vue'),
    // FE-210：路由 /basedata/bom
    'basedata.bom.list': () => import('./pages/BomListPage.vue'),
    // FE-209：路由 /basedata/routing
    'basedata.routing.list': () => import('./pages/RoutingListPage.vue'),
    // FE-208：路由 /basedata/defect-item、/basedata/process
    'basedata.defect_item.list': () => import('./pages/DefectItemListPage.vue'),
    'basedata.process.list': () => import('./pages/ProcessListPage.vue'),
    // FE-305：路由 /basedata/equipment-type、/basedata/equipment
    'basedata.equipment_type.list': () => import('./pages/EquipmentTypeListPage.vue'),
    'basedata.equipment.list': () => import('./pages/EquipmentListPage.vue'),
  },
})
