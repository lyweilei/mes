import { filterOperatorsOf, isValuelessOperator, type ListSchema } from '@mes/shared'
import { computed, ref, type Ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { useShellStore } from '@/platform/layout/shell.store'
import { fieldLabel } from '@/platform/schema-form/field-text'

export type QueryFieldPreference = { key: string; visible: boolean }

/** 快捷查询字段：按用户偏好排序 / 显隐（本地保存），默认只显示前 3 个，展开后显示全部。 */
export function useQueryFields(
  schema: () => ListSchema,
  expanded: Ref<boolean>,
  /** 给了标题时，编码字段前额外提供一个「按编码选择」的查询项（key 为 $code） */
  codeLookupTitle?: string,
) {
  const { t } = useI18n()
  const user = useShellStore().user
  const storageKey =
    user && ['material-query', user.tenantId, user.userId, schema().listCode].join(':')
  function preferences(): QueryFieldPreference[] {
    if (!storageKey) return []
    try {
      const saved = JSON.parse(localStorage.getItem(storageKey) ?? '[]')
      return Array.isArray(saved)
        ? saved.filter((item) => typeof item?.key === 'string' && typeof item.visible === 'boolean')
        : []
    } catch {
      return []
    }
  }
  const order = ref(preferences())
  const fields = computed(() => {
    const available = schema().fields.flatMap((field) => {
      const ops = filterOperatorsOf(field)
      const operator =
        field.type === 'text' && ops.includes('contains')
          ? 'contains'
          : field.options && ops.includes('in')
            ? 'in'
            : (ops.find((op) => !isValuelessOperator(op)) ?? ops[0])
      if (!operator) return []
      const item = {
        key: field.key,
        title: fieldLabel(t, field),
        field,
        type: field.type,
        operator,
      }
      return codeLookupTitle && field.key === 'code' && ops.includes('eq') && operator !== 'eq'
        ? [
            {
              ...item,
              key: '$code',
              title: codeLookupTitle,
              operator: 'eq' as const,
            },
            item,
          ]
        : [item]
    })
    const byKey = new Map(available.map((item) => [item.key, item]))
    const sorted = order.value.flatMap((pref) => {
      const item = byKey.get(pref.key)
      byKey.delete(pref.key)
      return item ? [{ ...item, visible: pref.visible }] : []
    })
    return [...sorted, ...Array.from(byKey.values(), (item) => ({ ...item, visible: true }))]
  })
  const enabled = computed(() => fields.value.filter((item) => item.visible))
  const shown = computed(() => (expanded.value ? enabled.value : enabled.value.slice(0, 3)))
  function save(next: QueryFieldPreference[]) {
    order.value = next.map(({ key, visible }) => ({ key, visible }))
    if (storageKey) {
      try {
        localStorage.setItem(storageKey, JSON.stringify(order.value))
      } catch {
        /* 浏览器禁用存储时仅在当前页面生效 */
      }
    }
  }
  function move(from: string, to: string) {
    const next = [...fields.value]
    const index = next.findIndex((item) => item.key === from)
    const target = next.findIndex((item) => item.key === to)
    if (index < 0 || target < 0) return
    next.splice(target, 0, ...next.splice(index, 1))
    save(next)
  }
  return { fields, enabled, shown, save, move }
}
