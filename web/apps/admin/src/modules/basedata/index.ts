import { defineModule } from '@/platform/module/define-module'
import { recordSfPage } from '@/platform/record-page/define-record-page'

import {
  defectItemPage,
  departmentPage,
  equipmentPage,
  equipmentTypePage,
  processPage,
  unitPage,
} from './pages/record-pages'

export default defineModule({
  code: 'basedata',
  // 可打印的业务对象（顶栏「打印模板」按钮）：与后端 `PrintObjects` 一致
  printObjects: {
    'basedata.material.list': 'basedata.material',
    'basedata.routing.list': 'basedata.routing',
  },
  pages: {
    // 页面 key ↔ 菜单路由约定见 router/dynamic-routes.ts：/basedata/department
    'basedata.department.list': () => recordSfPage(departmentPage),
    'basedata.user.list': () => import('./pages/UserListPage.vue'),
    // FE-110：路由 /basedata/unit（记录页）、/basedata/material
    'basedata.unit.list': () => recordSfPage(unitPage),
    'basedata.material.list': () => import('./pages/MaterialListPage.vue'),
    // FE-210：路由 /basedata/bom
    'basedata.bom.list': () => import('./pages/BomListPage.vue'),
    // FE-209：路由 /basedata/routing
    'basedata.routing.list': () => import('./pages/RoutingListPage.vue'),
    // FE-208：路由 /basedata/defect-item、/basedata/process
    'basedata.defect_item.list': () => recordSfPage(defectItemPage),
    'basedata.process.list': () => recordSfPage(processPage),
    // FE-305：路由 /basedata/equipment-type、/basedata/equipment
    'basedata.equipment_type.list': () => recordSfPage(equipmentTypePage),
    'basedata.equipment.list': () => recordSfPage(equipmentPage),
  },
})
