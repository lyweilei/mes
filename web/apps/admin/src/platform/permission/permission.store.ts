import type { MyPermissionsDto } from '@mes/api-client'
import { defineStore } from 'pinia'
import { ref } from 'vue'

/**
 * 当前用户的功能权限（FE-101）：`GET /api/kernel/permissions/me` 的结果。
 * 只决定「显示什么」，真正的拦截在后端（规范 07 §6）。随外壳数据一起加载，退出登录时清空。
 */
export const usePermissionStore = defineStore('permission', () => {
  const isAdmin = ref(false)
  const codes = ref<ReadonlySet<string>>(new Set())
  const loaded = ref(false)

  function apply(dto: MyPermissionsDto): void {
    isAdmin.value = dto.isAdmin
    codes.value = new Set(dto.codes)
    loaded.value = true
  }

  /** 是否拥有权限；租户管理员隐含全部权限；未加载完成时一律没有 */
  function can(code: string): boolean {
    return loaded.value && (isAdmin.value || codes.value.has(code))
  }

  /** 满足任意一项即可 */
  function canAny(required: string | readonly string[]): boolean {
    return (typeof required === 'string' ? [required] : required).some(can)
  }

  function reset(): void {
    isAdmin.value = false
    codes.value = new Set()
    loaded.value = false
  }

  return { isAdmin, codes, loaded, apply, can, canAny, reset }
})
