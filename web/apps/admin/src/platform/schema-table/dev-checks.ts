import { checkListSchema, type ListSchema } from '@mes/shared'

import { isKnownType } from '@/platform/schema-form/field-text'

/** 开发环境下提示 Schema 的契约问题与不认识的字段类型（生产构建不输出） */
export function warnSchemaProblems(schema: ListSchema): void {
  if (import.meta.env.DEV) {
    const problems = checkListSchema(schema)
    if (problems.length > 0) {
      console.warn(`[SfTable] ${schema.listCode} schema problems`, problems)
    }
  }
  for (const field of schema.fields.filter((item) => !isKnownType(item.type))) {
    console.warn(`[SfTable] unknown field type '${field.type}' of ${field.key}, shown as text`)
  }
}
