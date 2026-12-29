import type { ListColumn, ListSchema, SortSpec } from '@mes/shared'
import { ElMessage } from 'element-plus'
import { computed, ref, shallowRef, type Ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { useShellStore } from '@/platform/layout/shell.store'

import type { SavedView } from './types'

interface Options {
  schema: () => ListSchema
  enhanced: () => boolean | undefined
  newDefaultFields: () => string[] | undefined
  sort: Ref<SortSpec[]>
  rowHeight: Ref<number>
  columnSettings: Ref<ListColumn[]>
  /** 合法的行高档位 */
  heights: number[]
}

/**
 * 表格的个人偏好（本地保存）：列顺序 / 显隐、排序、行高，按「租户 + 用户 + 列表 + 视图」分键，
 * 视图版本变化时旧偏好作废。`settings` 是当前视图带的设置（可用字段、默认行高）。
 */
export function useTablePreferences(options: Options) {
  const { t } = useI18n()
  const shell = options.enhanced() ? useShellStore() : undefined
  const settings = shallowRef<SavedView['settings']>()
  const columnKey = ref('')
  let columnVersion = 0

  const columnSchema = computed(() => {
    const schema = options.schema()
    const keys = settings.value?.allowedFields
    if (!keys) return schema
    const fields = schema.fields.filter((field) => keys.includes(field.key))
    const columns = schema.columns.filter((column) => keys.includes(column.key))
    return {
      ...schema,
      fields,
      columns: columns.length ? columns : fields.slice(0, 1).map(({ key }) => ({ key })),
    }
  })
  const sortableFields = computed(() => columnSchema.value.fields.filter((field) => field.sortable))

  function saveOption(option: 'sort' | 'height', value: SortSpec[] | number) {
    if (!columnKey.value) return
    try {
      localStorage.setItem(
        columnKey.value + ':' + option,
        JSON.stringify({ version: columnVersion, value }),
      )
    } catch {
      ElMessage.warning(t('ui.kernel.schema_table.preference_error'))
    }
  }
  function readOption(option: 'sort' | 'height') {
    if (!columnKey.value) return
    try {
      const saved = JSON.parse(localStorage.getItem(columnKey.value + ':' + option) ?? 'null')
      if (saved?.version === columnVersion) return saved.value
    } catch {
      /* 忽略损坏的个人偏好 */
    }
  }
  function restoreOptions() {
    if (!options.enhanced()) return
    const height = readOption('height')
    options.rowHeight.value = options.heights.includes(height)
      ? height
      : (settings.value?.rowHeight ?? 36)
    const saved = readOption('sort')
    if (!Array.isArray(saved)) return
    const available = new Set(sortableFields.value.map((field) => field.key))
    const valid = saved
      .filter(
        (item) => item && ['asc', 'desc'].includes(item.direction) && available.delete(item.field),
      )
      .slice(0, 5)
    if (!saved.length || valid.length) options.sort.value = valid
  }
  function setHeight(height: number) {
    options.rowHeight.value = height
    saveOption('height', height)
  }

  function setPreferenceKey(view: SavedView | null) {
    const user = shell?.user
    columnKey.value = user
      ? [
          'table-columns',
          user.tenantId,
          user.userId,
          options.schema().listCode,
          view?.id || 'builtin',
        ].join(':')
      : ''
    columnVersion = view?.version ?? 0
  }
  function restoreColumns() {
    if (!columnKey.value) return
    try {
      const saved = JSON.parse(localStorage.getItem(columnKey.value) ?? 'null')
      if (saved?.version !== columnVersion || !Array.isArray(saved.columns)) return
      const remaining = new Set(columnSchema.value.fields.map((field) => field.key))
      const valid = saved.columns.filter((c: ListColumn) => c && remaining.delete(c.key))
      if (valid.length) {
        for (const key of options.newDefaultFields() ?? []) {
          if (remaining.has(key) && !saved.knownFields?.includes(key)) valid.push({ key })
        }
        options.columnSettings.value = valid
      }
    } catch {
      /* 本地偏好不可用时沿用视图定义 */
    }
  }
  function configureColumns(next: ListColumn[]) {
    options.columnSettings.value = next
    if (!columnKey.value) return
    try {
      localStorage.setItem(
        columnKey.value,
        JSON.stringify({
          version: columnVersion,
          columns: next,
          knownFields: options.newDefaultFields(),
        }),
      )
    } catch {
      ElMessage.warning(t('ui.kernel.schema_table.column.storage_error'))
    }
  }

  return {
    settings,
    columnKey,
    columnSchema,
    sortableFields,
    saveOption,
    restoreOptions,
    setHeight,
    setPreferenceKey,
    restoreColumns,
    configureColumns,
  }
}
