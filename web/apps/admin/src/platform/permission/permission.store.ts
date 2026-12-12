import { createPermissions } from '@mes/shared'
import { defineStore } from 'pinia'

/**
 * 当前用户的功能权限（FE-101）：`GET /api/kernel/permissions/me` 的结果。
 * 逻辑与微信端共用（`@mes/shared` 的 `createPermissions`，FE-009）；随外壳数据一起加载，退出登录时清空。
 */
export const usePermissionStore = defineStore('permission', () => createPermissions())
