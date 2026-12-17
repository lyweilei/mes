import { isProblemDetails, type MyDepartmentDto } from '@mes/api-client'
import { ref, shallowRef } from 'vue'

import { useApi } from '@/platform/api/api-clients'

/** 后端：用户属于多个部门而请求没带部门（kernel.approval.department_required） */
export const DEPARTMENT_REQUIRED = 'kernel.approval.department_required'

/**
 * 提交审批时选部门（FE-206）：先不带部门提交；后端回「属于多个部门」时弹出选择框，选定后带部门重试。
 * 候选 = 当前用户所属的启用部门（`GET /api/basedata/me/departments`，只要登录，不需要部门 / 用户查看权限）。
 * 取消选择时 `submit` 返回 `null`，调用方不提示、不刷新。
 */
export function useSubmitWithDepartment() {
  const api = useApi()
  const open = ref(false)
  const options = shallowRef<MyDepartmentDto[]>([])
  let settle: ((id: string | null) => void) | null = null

  async function candidates(): Promise<MyDepartmentDto[]> {
    return (await api.basedata.listMyDepartments()).items
  }

  function pick(): Promise<string | null> {
    return new Promise((resolve) => {
      settle = resolve
      open.value = true
    })
  }

  function choose(id: string | null): void {
    open.value = false
    settle?.(id)
    settle = null
  }

  async function submit<T>(call: (departmentId?: string) => Promise<T>): Promise<T | null> {
    let required: unknown
    try {
      return await call()
    } catch (error) {
      if (!isProblemDetails(error) || error.code !== DEPARTMENT_REQUIRED) {
        throw error
      }
      required = error
    }
    options.value = await candidates()
    if (options.value.length === 0) {
      // 所属部门都已停用：没有可选项，不弹空选择框，把原错误交给调用方提示
      throw required
    }
    const departmentId = await pick()
    return departmentId === null ? null : call(departmentId)
  }

  return { open, options, submit, choose }
}
