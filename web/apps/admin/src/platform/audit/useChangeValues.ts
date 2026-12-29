import type { AuditLogDto, FieldChange, FieldDefinitionDto } from '@mes/api-client'
import { reactive } from 'vue'
import { useI18n } from 'vue-i18n'
import { useApi } from '@/platform/api/api-clients'

type Reference = NonNullable<FieldDefinitionDto['reference']>
type Value = FieldChange['old']

// 每个抽屉单独缓存。按引用目标合并当前页的新旧值，不修改日志原文。
export function useChangeValues(
  definition: (code: string, key: string) => FieldDefinitionDto | undefined,
) {
  const api = useApi()
  const { t, te } = useI18n()
  const names = reactive(new Map<string, string>())
  const keyOf = (ref: Reference, id: string) => ref.objectCode + ':' + id
  const data = api.basedata
  // 候选列表可能不包含已停用的历史记录，按 ID 补查仍有权限查看的记录。
  const readers: Record<string, (id: string) => Promise<{ values: unknown }>> = {
    'basedata.unit': (id) => data.getUnit(id),
    'basedata.routing': (id) => data.getRouting(id),
    'basedata.material': (id) => data.getMaterial(id),
    'basedata.department': (id) => data.getDepartment(id),
    'basedata.user': (id) => data.getUser(id),
    'basedata.process': (id) => data.getProcess(id),
    'basedata.defect_item': (id) => data.getDefectItem(id),
    'basedata.equipment_type': (id) => data.getEquipmentType(id),
    'basedata.equipment': (id) => data.getEquipment(id),
  }
  async function resolve(ref: Reference, ids: Set<string>) {
    try {
      const result = await api.lookup(ref.lookupUrl, { keyword: '', page: 1, pageSize: 100 })
      for (const item of result.items) {
        if (item.label && ids.delete(item.id)) names.set(keyOf(ref, item.id), item.label)
      }
    } catch {
      /* 候选不可用时继续尝试详情 */
    }
    const read = readers[ref.objectCode]
    if (!read) return
    const pending = [...ids]
    const worker = async () => {
      while (pending.length) {
        const id = pending.pop()!
        try {
          const { values } = await read(id)
          if (
            values &&
            typeof values === 'object' &&
            'name' in values &&
            typeof values.name === 'string' &&
            values.name
          )
            names.set(keyOf(ref, id), values.name)
        } catch {
          /* 已删除或无权查看，保留不可用提示 */
        }
      }
    }
    await Promise.all(Array.from({ length: Math.min(3, pending.length) }, worker))
  }
  async function load(code: string, logs: AuditLogDto[]) {
    const groups = new Map<string, { ref: Reference; ids: Set<string> }>()
    for (const log of logs)
      for (const change of log.changes) {
        const ref = definition(log.objectCode ?? code, change.field)?.reference
        if (!ref) continue
        for (const value of [change.old, change.new]) {
          for (const id of Array.isArray(value) ? value : [value]) {
            if (typeof id !== 'string' || !id || names.has(keyOf(ref, id))) continue
            if (!groups.has(ref.objectCode)) groups.set(ref.objectCode, { ref, ids: new Set() })
            groups.get(ref.objectCode)!.ids.add(id)
          }
        }
      }
    await Promise.all([...groups.values()].map(({ ref, ids }) => resolve(ref, ids)))
  }
  function display(code: string, key: string, value: Value): Value {
    if (Array.isArray(value)) return value.map((v) => display(code, key, v) ?? null)
    if (value == null || value === '') return value
    const field = definition(code, key)
    const unavailable = () => t('ui.kernel.audit.name_unavailable')
    if (field?.reference) return names.get(keyOf(field.reference, String(value))) ?? unavailable()
    if (field?.type === 'select' || field?.type === 'multiSelect') {
      const option = field.options?.find((o) => o.value === String(value))
      if (option?.label) return option.label
      if (option?.labelKey && te(option.labelKey)) return t(option.labelKey)
      return unavailable()
    }
    if (!field && code === 'basedata.material' && key === 'categoryId') return unavailable()
    return value
  }
  function changes(code: string, items: FieldChange[]) {
    return items.map((item) => ({
      ...item,
      old: display(code, item.field, item.old),
      new: display(code, item.field, item.new),
    }))
  }
  return { load, changes }
}
