import type { FieldDefinitionDto, FieldSource, FieldType } from '@mes/api-client'

/** 资源键用蛇形（规范 05 §2）：`multiSelect` → `multi_select` */
const snake = (value: string): string => value.replace(/[A-Z]/g, (c) => `_${c.toLowerCase()}`)

/** 字段类型的显示名资源键 `enum.kernel.field_type.*` */
export const fieldTypeLabelKey = (type: FieldType): string =>
  `enum.kernel.field_type.${snake(type)}`

/** 字段来源的显示名资源键 `enum.kernel.field_source.*` */
export const fieldSourceLabelKey = (source: FieldSource): string =>
  `enum.kernel.field_source.${source}`

/** 字段名称：自定义字段为录入的文本，预置字段取资源键（规范 05 §1）；都没有时显示键 */
export function fieldName(t: (key: string) => string, field: FieldDefinitionDto): string {
  if (field.label) {
    return field.label
  }
  return field.labelKey ? t(field.labelKey) : field.key
}
