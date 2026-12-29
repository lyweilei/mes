import { getFieldValue, type ListSchema, type RecordData } from '@mes/shared'
import { useI18n } from 'vue-i18n'

import { saveFile } from '@/platform/api/download'
import { formatFieldValue } from '@/platform/schema-form/field-text'

import type { buildColumns } from './table-columns'

type Column = ReturnType<typeof buildColumns>[number]

/** 把勾选的记录按当前可见字段导出为 CSV（跨页勾选可能不符合当前筛选条件，所以不走服务端导出）。 */
export function useSelectionCsv(options: {
  schema: () => ListSchema
  columns: () => Column[]
  selectedRows: () => RecordData[]
  canExport: () => boolean
}) {
  const { t, locale } = useI18n()

  function quote(value: string): string {
    const safe = /^\s*[=+@-]/.test(value) ? "'" + value : value
    return '"' + safe.replaceAll('"', '""') + '"'
  }

  function exportSelected(): void {
    const fields = options.columns().filter((column) => column.field.exportable !== false)
    const rows = options.selectedRows()
    if (!options.canExport() || !fields.length || !rows.length) return
    const lines = [fields.map((column) => quote(column.title)).join(',')]
    for (const row of rows) {
      lines.push(
        fields
          .map(({ field, key }) => {
            const text = formatFieldValue(field, getFieldValue(row.values, key), {
              t,
              locale: locale.value,
              display: row.display,
            })
            return quote(Array.isArray(text) ? text.join(', ') : text)
          })
          .join(','),
      )
    }
    const data = new Blob(['﻿', lines.join('\r\n')], { type: 'text/csv;charset=utf-8' })
    saveFile({ data, status: 200 }, options.schema().listCode + '.csv')
  }

  return { exportSelected }
}
