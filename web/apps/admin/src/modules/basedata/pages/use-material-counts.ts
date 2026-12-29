import { getFieldValue, type FilterCondition, type RecordData, type FieldOption } from '@mes/shared'
import { shallowRef, watch, type Ref } from 'vue'
import type { ListQueryFn } from '@/platform/schema-table/types'

export function useMaterialCounts(
  props: { rows: RecordData[]; total: number; applied: FilterCondition[]; query: ListQueryFn },
  group: Ref<string>,
  types: Readonly<Ref<FieldOption[]>>,
) {
  const counts = shallowRef<Record<string, number>>({})
  // 结果完整时直接计数；分页或已选属性时用相同查询条件下各属性的总数。
  watch(
    () => props.rows,
    async (rows, _, onCleanup) => {
      let stale = false
      onCleanup(() => {
        stale = true
      })
      const filters = props.applied.filter(
        (item) => item.field !== group.value || item.operator !== 'eq',
      )
      const complete = filters.length === props.applied.length && rows.length === props.total
      const entries = await Promise.all(
        types.value.map(async ({ value }) => {
          if (complete)
            return [
              value,
              rows.filter((row) => getFieldValue(row.values, group.value) === value).length,
            ] as const
          try {
            const result = await props.query({
              page: 1,
              pageSize: 1,
              filters: [...filters, { field: group.value, operator: 'eq', value }],
            })
            return [value, result.total] as const
          } catch {
            return null
          }
        }),
      )
      if (!stale) counts.value = Object.fromEntries(entries.filter((entry) => entry !== null))
    },
  )

  return counts
}
