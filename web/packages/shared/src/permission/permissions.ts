import type { MyPermissionsDto } from '@mes/api-client'
import { ref } from 'vue'

/**
 * 当前用户的功能权限（`GET /api/kernel/permissions/me`），后台端与微信端共用（07 §6）。
 * 只决定「显示什么」，真正的拦截在后端。各端把它包进自己的 Pinia store。
 */
export function createPermissions() {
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
}
