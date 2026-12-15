/**
 * 明细子表的值与校验（契约 §4.4、ADR 0057）。
 * 行是 `{ id, 预置列值…, ext }`；新行 `id` 为 null。行内校验复用表头的 validateField（ADR 0057 第 12 条）。
 * 错误路径三种粒度：单元格 `lines[3].qty`、整行 `lines[3]`（服务端）、整个子表 `lines`。
 */
import { cloneJson, getFieldValue, setFieldValue } from './values'
import { validateField } from './validation'
import type { FieldError, FormDetail, FormSchema, JsonValue } from './types'

type Row = Record<string, JsonValue>

/** 子表行：对象数组，其他形状一律视为没有行 */
export function detailRows(values: Row, detail: FormDetail): Row[] {
  const rows = values[detail.key]
  return Array.isArray(rows)
    ? rows.filter(
        (row): row is Row => typeof row === 'object' && row !== null && !Array.isArray(row),
      )
    : []
}

/** 新增一行：`id` 为 null，列的 `defaultValue` 在新增行时填入（ADR 0057 第 13 条，新建与编辑都适用） */
export function createDetailRow(detail: FormDetail): Row {
  const row: Row = { id: null }
  for (const column of detail.fields) {
    const initial = column.defaultValue
    if (initial !== undefined && initial !== null) {
      setFieldValue(row, column.key, cloneJson(initial))
    }
  }
  return row
}

/** 单元格的错误路径：`lines[3].qty` */
export const cellPath = (detailKey: string, index: number, columnKey: string): string =>
  `${detailKey}[${index}].${columnKey}`

/**
 * 校验全部子表：每行每列（计算列除外，由 validateField 跳过）按表头同一套规则，
 * 再检查 `minRows` / `maxRows`。`original` 为记录修改前的值，按行 `id` 找原行以判定停用选项。
 */
export function validateDetails(schema: FormSchema, values: Row, original?: Row): FieldError[] {
  const errors: FieldError[] = []
  for (const detail of schema.details ?? []) {
    const rows = detailRows(values, detail)
    const originals = new Map(
      original
        ? detailRows(original, detail).flatMap((row) =>
            typeof row.id === 'string' ? [[row.id, row] as const] : [],
          )
        : [],
    )
    rows.forEach((row, index) => {
      const before = typeof row.id === 'string' ? originals.get(row.id) : undefined
      for (const column of detail.fields) {
        const error = validateField(column, getFieldValue(row, column.key), {
          original: before ? getFieldValue(before, column.key) : undefined,
        })
        if (error) {
          errors.push({ ...error, field: cellPath(detail.key, index, column.key) })
        }
      }
    })
    if (detail.minRows != null && rows.length < detail.minRows) {
      errors.push({
        field: detail.key,
        code: 'validation.min_rows',
        messageKey: 'validation.min_rows',
        args: { min: detail.minRows },
      })
    } else if (detail.maxRows != null && rows.length > detail.maxRows) {
      errors.push({
        field: detail.key,
        code: 'validation.max_rows',
        messageKey: 'validation.max_rows',
        args: { max: detail.maxRows },
      })
    }
  }
  return errors
}
