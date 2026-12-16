import type { PrintFieldDto } from '@mes/api-client'

/** 设计器里字段的显示名：自定义字段取录入的名称，预置字段取资源键；都没有时显示键（同字段管理） */
export function printFieldName(
  t: (key: string) => string,
  field: Pick<PrintFieldDto, 'key' | 'label' | 'labelKey'>,
): string {
  if (field.label) {
    return field.label
  }
  return field.labelKey ? t(field.labelKey) : field.key
}
