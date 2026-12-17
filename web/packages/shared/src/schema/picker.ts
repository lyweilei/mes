/**
 * 选择器子表（契约 §4.4，1.2）的取值与字段权限。
 * 数据格式与普通子表相同（行数组，按行 id 对比）；选择器只是把「选中的目标」映射成行。
 */
import type { FormDetail, JsonValue } from './types'

type Row = Record<string, JsonValue>

export const isPickerDetail = (detail: FormDetail): boolean =>
  detail.layout === 'picker' && detail.pickerColumn != null

/**
 * 选择列的访问状态：不可见（`hidden`）时不渲染也不提交，只读（列或整个子表）时只展示已选项、同样不提交。
 * 不提交 = 服务端把未提交的子表视为未修改（ADR 0062 #3），否则已有行会被当成全部取消而删光。
 */
export function pickerAccess(
  detail: FormDetail,
  formReadonly = false,
): { visible: boolean; locked: boolean } {
  const column = detail.fields.find((field) => field.key === detail.pickerColumn)
  return {
    visible: column !== undefined && column.hidden !== true,
    locked: formReadonly || detail.readonly === true || column?.readonly === true,
  }
}

/** 该子表是否随表单提交 */
export function isSubmittable(detail: FormDetail): boolean {
  if (!isPickerDetail(detail)) {
    return true
  }
  const { visible, locked } = pickerAccess(detail)
  return visible && !locked
}

/** 子表行 → 已选目标 ID（按行顺序，忽略没有目标的行） */
export function pickedTargets(rows: unknown, column: string): string[] {
  if (!Array.isArray(rows)) {
    return []
  }
  return (rows as Row[]).flatMap((row) => {
    const target = row?.[column]
    return typeof target === 'string' && target !== '' ? [target] : []
  })
}

/**
 * 已选目标 → 子表行：目标没变的行沿用原行（保留行 id，取消再选复用 id），
 * 新选的目标是 `id: null` 的新行，不再选中的目标其行不提交即为删除。
 */
export function rebuildPickerRows(targets: string[], existing: unknown, column: string): Row[] {
  const kept = new Map<string, Row>()
  if (Array.isArray(existing)) {
    for (const row of existing as Row[]) {
      const target = row?.[column]
      if (typeof target === 'string') {
        kept.set(target, row)
      }
    }
  }
  return [...new Set(targets)].map((target) => kept.get(target) ?? { id: null, [column]: target })
}
