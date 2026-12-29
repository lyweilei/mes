import { buildFilters, type FilterCondition, type ListSchema } from '@mes/shared'
import { shallowRef } from 'vue'
import { useShellStore } from '@/platform/layout/shell.store'

// 快捷查询（筛选区的查询条件，按用户 + 列表本地保存）只在发出列表和导出请求时叠加，不进入表格的视图快照。
export function useQuickQuery() {
  const shell = useShellStore()
  const applied = shallowRef<FilterCondition[]>([])
  const group = shallowRef<FilterCondition>()
  let key = ''
  let saved: FilterCondition[] = []
  function restore(schema: ListSchema) {
    const user = shell.user
    key = user
      ? ['material-query-values', user.tenantId, user.userId, schema.listCode].join(':')
      : ''
    saved = []
    group.value = undefined
    try {
      const values = key && JSON.parse(localStorage.getItem(key) ?? '[]')
      if (Array.isArray(values))
        saved = buildFilters(
          schema,
          values.filter((v) => v && typeof v.field === 'string'),
        ).filters
    } catch {
      /* 无法读取时仍允许临时查询 */
    }
    applied.value = saved
  }
  function persist(values: FilterCondition[]) {
    if (!key) return false
    try {
      if (values.length) localStorage.setItem(key, JSON.stringify(values))
      else localStorage.removeItem(key)
      saved = values
      return true
    } catch {
      return false
    }
  }
  function hide(matches: (item: FilterCondition) => boolean) {
    if (saved.some(matches) && !persist(saved.filter((item) => !matches(item)))) return false
    return true
  }
  function combine(base: FilterCondition[] | null = []) {
    const filters = [...(base ?? []), ...applied.value]
    if (group.value) filters.push(group.value)
    return filters
  }
  return { applied, group, restore, persist, hide, combine }
}
export type QuickQuery = ReturnType<typeof useQuickQuery>
