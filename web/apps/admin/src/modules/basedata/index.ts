import { defineModule } from '@/platform/module/define-module'
import { recordPage } from '@/platform/record-page/define-record-page'

import {
  defectItemPage,
  departmentPage,
  equipmentPage,
  equipmentTypePage,
  materialCategoryPage,
  processPage,
  unitPage,
} from './pages/record-pages'

export default defineModule({
  code: 'basedata',
  pages: {
    // 页面 key ↔ 菜单路由约定见 router/dynamic-routes.ts：/basedata/department
    'basedata.department.list': () => recordPage(departmentPage),
    'basedata.user.list': () => import('./pages/UserListPage.vue'),
    // FE-110：路由 /basedata/unit（记录页）、/basedata/material-category、/basedata/material
    'basedata.unit.list': () => recordPage(unitPage),
    'basedata.material_category.list': () => recordPage(materialCategoryPage),
    'basedata.material.list': () => import('./pages/MaterialListPage.vue'),
    // FE-210：路由 /basedata/bom
    'basedata.bom.list': () => import('./pages/BomListPage.vue'),
    // FE-209：路由 /basedata/routing
    'basedata.routing.list': () => import('./pages/RoutingListPage.vue'),
    // FE-208：路由 /basedata/defect-item、/basedata/process
    'basedata.defect_item.list': () => recordPage(defectItemPage),
    'basedata.process.list': () => recordPage(processPage),
    // FE-305：路由 /basedata/equipment-type、/basedata/equipment
    'basedata.equipment_type.list': () => recordPage(equipmentTypePage),
    'basedata.equipment.list': () => recordPage(equipmentPage),
  },
})
