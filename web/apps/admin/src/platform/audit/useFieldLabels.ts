import type { FieldDefinitionDto } from '@mes/api-client'
import { reactive } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'

import { fieldLabel } from './audit-format'

/**
 * 日志里字段键的显示名：按对象取字段清单（自定义字段的名称是租户录入的文本）并缓存，
 * 取不到清单的对象（部门、用户等）退回约定的资源键或字段键（`fieldLabel`）。
 */
export function useFieldLabels() {
  const { t, te } = useI18n()
  const api = useApi()
  const definitions = reactive(new Map<string, Map<string, FieldDefinitionDto>>())
  const requested = new Set<string>()

  async function load(objectCodes: Iterable<string | null | undefined>): Promise<void> {
    const wanted = [...new Set([...objectCodes].filter((c): c is string => !!c))].filter(
      (code) => !requested.has(code),
    )
    wanted.forEach((code) => requested.add(code))
    const found = await Promise.allSettled(wanted.map((code) => api.kernel.listFields(code)))
    found.forEach((result, index) => {
      const fields = result.status === 'fulfilled' ? result.value : []
      definitions.set(wanted[index] as string, new Map(fields.map((f) => [f.key, f])))
    })
  }

  const label = (objectCode: string | null | undefined, key: string): string =>
    fieldLabel(t, te, objectCode, key, definitions.get(objectCode ?? '') ?? new Map())

  const definition = (code: string, key: string) => definitions.get(code)?.get(key)
  return { load, label, definition }
}
