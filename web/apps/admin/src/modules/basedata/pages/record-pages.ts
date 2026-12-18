import { saveFile } from '@/platform/api/download'
import type { RecordPageConfig } from '@/platform/record-page/types'

/**
 * 只有「Schema 表格 + Schema 表单 + 删除」的基础资料页（FE-208 / FE-305）：不手写 CRUD 页面，
 * 只把生成客户端的方法对到通用记录页（platform/record-page）。列、筛选、表单控件来自后端 Schema。
 */

/** 设备（F-B08）：页面 key `basedata.equipment.list` */
export const equipmentPage: RecordPageConfig = {
  objectCode: 'basedata.equipment',
  permission: 'basedata.equipment',
  source: (api) => ({
    query: (request) => api.basedata.queryEquipments(request),
    exportData: async (request) => {
      saveFile(await api.basedata.exportEquipments(request), 'equipments.xlsx')
    },
    get: (id) => api.basedata.getEquipment(id),
    create: (request) => api.basedata.createEquipment(request),
    update: (id, request) => api.basedata.updateEquipment(id, request),
    remove: (id) => api.basedata.deleteEquipment(id),
  }),
}

/** 设备类型（F-B08） */
export const equipmentTypePage: RecordPageConfig = {
  objectCode: 'basedata.equipment_type',
  permission: 'basedata.equipment_type',
  source: (api) => ({
    query: (request) => api.basedata.queryEquipmentTypes(request),
    exportData: async (request) => {
      saveFile(await api.basedata.exportEquipmentTypes(request), 'equipment-types.xlsx')
    },
    get: (id) => api.basedata.getEquipmentType(id),
    create: (request) => api.basedata.createEquipmentType(request),
    update: (id, request) => api.basedata.updateEquipmentType(id, request),
    remove: (id) => api.basedata.deleteEquipmentType(id),
  }),
}

/** 计量单位（F-B01）：精度位数、取舍规则、状态由 Schema 表单渲染 */
export const unitPage: RecordPageConfig = {
  objectCode: 'basedata.unit',
  permission: 'basedata.unit',
  source: (api) => ({
    query: (request) => api.basedata.queryUnits(request),
    exportData: async (request) => {
      saveFile(await api.basedata.exportUnits(request), 'units.xlsx')
    },
    get: (id) => api.basedata.getUnit(id),
    create: (request) => api.basedata.createUnit(request),
    update: (id, request) => api.basedata.updateUnit(id, request),
    remove: (id) => api.basedata.deleteUnit(id),
  }),
}

/** 部门（F-B07）：树形，一次取全部（数据范围内）按 parentId 组树；删除确认里显示部门名称 */
export const departmentPage: RecordPageConfig = {
  objectCode: 'basedata.department',
  permission: 'basedata.department',
  labelField: 'name',
  tree: { parentField: 'parentId', columns: ['name', 'code', 'leaderUserId', 'status'] },
  source: (api) => ({
    query: (request) => api.basedata.queryDepartments(request),
    exportData: async (request) => {
      saveFile(await api.basedata.exportDepartments(request), 'departments.xlsx')
    },
    get: (id) => api.basedata.getDepartment(id),
    create: (request) => api.basedata.createDepartment(request),
    update: (id, request) => api.basedata.updateDepartment(id, request),
    remove: (id) => api.basedata.deleteDepartment(id),
  }),
}

/** 物料分类（F-B02）：树形，一次取全部分类按 parentId 组树；删除确认里显示分类名称 */
export const materialCategoryPage: RecordPageConfig = {
  objectCode: 'basedata.material_category',
  permission: 'basedata.material_category',
  labelField: 'name',
  tree: { parentField: 'parentId', columns: ['name', 'code', 'codeSegment'] },
  source: (api) => ({
    query: (request) => api.basedata.queryMaterialCategories(request),
    exportData: async (request) => {
      saveFile(await api.basedata.exportMaterialCategories(request), 'material-categories.xlsx')
    },
    get: (id) => api.basedata.getMaterialCategory(id),
    create: (request) => api.basedata.createMaterialCategory(request),
    update: (id, request) => api.basedata.updateMaterialCategory(id, request),
    remove: (id) => api.basedata.deleteMaterialCategory(id),
  }),
}

/** 不良品项（F-B11） */
export const defectItemPage: RecordPageConfig = {
  objectCode: 'basedata.defect_item',
  permission: 'basedata.defect_item',
  source: (api) => ({
    query: (request) => api.basedata.queryDefectItems(request),
    exportData: async (request) => {
      saveFile(await api.basedata.exportDefectItems(request), 'defect-items.xlsx')
    },
    get: (id) => api.basedata.getDefectItem(id),
    create: (request) => api.basedata.createDefectItem(request),
    update: (id, request) => api.basedata.updateDefectItem(id, request),
    remove: (id) => api.basedata.deleteDefectItem(id),
  }),
}

/** 工序（F-B04）：报工用户、不良品项两个选择器子表由 Schema 表单直接渲染 */
export const processPage: RecordPageConfig = {
  objectCode: 'basedata.process',
  permission: 'basedata.process',
  source: (api) => ({
    query: (request) => api.basedata.queryProcesses(request),
    exportData: async (request) => {
      saveFile(await api.basedata.exportProcesses(request), 'processes.xlsx')
    },
    get: (id) => api.basedata.getProcess(id),
    create: (request) => api.basedata.createProcess(request),
    update: (id, request) => api.basedata.updateProcess(id, request),
    remove: (id) => api.basedata.deleteProcess(id),
  }),
}

/**
 * 用户（F-A / F-B06）：账号、姓名、所属部门（多值引用）、状态由 Schema 渲染；用户不能删除（缺省 `remove`），
 * 换绑手机号、启用 / 停用与已用 / 购买数是 UserListPage 在通用页上补的操作（ADR 0087）。
 */
export const userPage: RecordPageConfig = {
  objectCode: 'basedata.user',
  permission: 'basedata.user',
  labelField: 'account',
  source: (api) => ({
    query: (request) => api.basedata.queryUsers(request),
    exportData: async (request) => {
      saveFile(await api.basedata.exportUsers(request), 'users.xlsx')
    },
    get: (id) => api.basedata.getUser(id),
    create: (request) => api.basedata.createUser(request),
    update: (id, request) => api.basedata.updateUser(id, request),
  }),
}
