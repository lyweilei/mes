import { isProblemDetails, type DepartmentDto } from '@mes/api-client'
import { ref, shallowRef } from 'vue'

import { useApi } from '@/platform/api/api-clients'
import { useShellStore } from '@/platform/layout/shell.store'

/** 后端：用户属于多个部门而请求没带部门（kernel.approval.department_required） */
export const DEPARTMENT_REQUIRED = 'kernel.approval.department_required'

/**
 * 提交审批时选部门（FE-206）：先不带部门提交；后端回「属于多个部门」时弹出选择框，选定后带部门重试。
 * 候选 = 当前用户所属部门（取不到用户资料或无权限时退回全部部门，由后端校验是否所属）。
 * 取消选择时 `submit` 返回 `null`，调用方不提示、不刷新。
 */
export function useSubmitWithDepartment() {
  const api = useApi()
  const shell = useShellStore()
  const open = ref(false)
  const options = shallowRef<DepartmentDto[]>([])
  let settle: ((id: string | null) => void) | null = null

  async function candidates(): Promise<DepartmentDto[]> {
    const all = (await api.basedata.listDepartments()).items
    const userId = shell.user?.userId
    if (!userId) {
      return all
    }
    try {
      const own = new Set((await api.basedata.getUser(userId)).departmentIds)
      const mine = all.filter((d) => own.has(d.id))
      return mine.length > 0 ? mine : all
    } catch {
      return all
    }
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
    try {
      return await call()
    } catch (error) {
      if (!isProblemDetails(error) || error.code !== DEPARTMENT_REQUIRED) {
        throw error
      }
    }
    options.value = await candidates()
    const departmentId = await pick()
    return departmentId === null ? null : call(departmentId)
  }

  return { open, options, submit, choose }
}
