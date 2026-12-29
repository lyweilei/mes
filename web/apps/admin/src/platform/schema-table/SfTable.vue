<script setup lang="ts">
import { Download } from '@element-plus/icons-vue'
import {
  isSupportedSchemaVersion,
  type FilterDraft,
  type ListColumn,
  type ListSchema,
  type SortSpec,
} from '@mes/shared'
import type { VxeTableInstance } from 'vxe-table'
import { computed, inject, provide, ref, useTemplateRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import SfColumnPicker from './SfColumnPicker.vue'
import SfFieldPicker from './SfFieldPicker.vue'
import SfFilterPanel from './SfFilterPanel.vue'
import SfTableGrid from './SfTableGrid.vue'
import SfTableViewTools from './SfTableViewTools.vue'
import SfViewBar from './SfViewBar.vue'
import { buildColumns, defaultColumns, toTableSort } from './table-columns'
import { warnSchemaProblems } from './dev-checks'
import { useColumnMenu } from './use-column-menu'
import { useRowSelection } from './use-row-selection'
import { useSelectionCsv } from './use-selection-csv'
import { useTableExport } from './use-table-export'
import { useTableQuery } from './use-table-query'
import { useTablePreferences } from './use-table-preferences'
import { useTableViewActions } from './use-table-view-actions'
import {
  REFERENCE_LOOKUP,
  type SfTableSlots,
  type ExportFn,
  type ListQueryFn,
  type ReferenceLookup,
  type TableViews,
  type SavedView,
  type ViewSnapshot,
} from './types'

/**
 * Schema 表格（契约 §5、§7，07 规范 §4）：按列表 Schema 渲染列、筛选面板（含自定义字段）、排序、分页与导出。
 * 数据接口由页面传入（通过生成的 API 客户端实现）；插槽 toolbar 放页面按钮，rowActions 放行操作。
 */
const props = defineProps<{
  schema: ListSchema
  query: ListQueryFn
  /** 省略或 Schema 未开放导出（export.enabled = false）时不显示导出按钮 */
  exportData?: ExportFn
  /** 引用字段筛选的候选查询 */
  lookup?: ReferenceLookup
  /** 提供视图接口时显示视图选择与保存（个人 / 公共视图，F-K03） */
  views?: TableViews
  /** 显示勾选列（批量打印等批量操作，FE-302）；勾选跨页保留，变化时通过 selectionChange 给出选中记录的 ID */
  selectable?: boolean
  /** 增强表格：表头点击弹出菜单（隐藏列 / 排序 / 冻结至该列），序号列悬停时变为勾选框 */
  enhanced?: boolean
  /** 旧版个人列偏好尚未包含的新增默认字段。 */
  newDefaultFields?: string[]
}>()
const emit = defineEmits<{ selectionChange: [ids: string[]] }>()
defineSlots<SfTableSlots>()

const { t } = useI18n()
provide(REFERENCE_LOOKUP, props.lookup ?? inject(REFERENCE_LOOKUP, undefined))

const supported = computed(() => isSupportedSchemaVersion(props.schema.schemaVersion))
const canExport = computed(() => props.schema.export.enabled && props.exportData !== undefined)

const {
  drafts,
  draftErrors,
  applied,
  sort,
  page,
  pageSize,
  rows,
  total,
  loading,
  errorTexts,
  load,
  search,
  reset,
  onSortChange,
  onPaginationChange,
  resetFor,
} = useTableQuery(
  () => props.schema,
  () => props.query,
)
const columnSettings = ref<ListColumn[]>([])
const tableKey = ref(0)
const gridView = useTemplateRef<{ table: VxeTableInstance | null }>('gridView')
const grid = computed(() => gridView.value?.table ?? null)

const columns = computed(() => buildColumns(props.schema, columnSettings.value, t))
const rowHeight = ref(36)
// 视图接口和已保存的个人设置使用旧档位值，渲染时映射为实际像素。
const heightPixels: Record<number, number> = { 32: 31, 36: 66, 44: 119 }
const heights = Object.keys(heightPixels).map(Number)
const initialSort = computed(() => toTableSort(sort.value))
function applyToolbarSort(next: SortSpec[]) {
  sort.value = next
  saveOption('sort', next)
  page.value = 1
  void load()
}

const {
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
} = useTablePreferences({
  schema: () => props.schema,
  enhanced: () => props.enhanced,
  newDefaultFields: () => props.newDefaultFields,
  sort,
  rowHeight,
  columnSettings,
  heights,
})
const {
  snapshot: takeSnapshot,
  applyView: restoreView,
  onColumnResize: resizeColumn,
} = useTableViewActions(
  () => props.schema,
  { drafts, draftErrors, applied, sort, page, columnSettings, tableKey },
  () => {
    restoreOptions()
    return load()
  },
)

function onColumnResize(event: Parameters<typeof resizeColumn>[0]) {
  resizeColumn(event)
  configureColumns(columnSettings.value)
}
function applyView(view: SavedView | null) {
  settings.value = view?.settings
  setPreferenceKey(view)
  restoreView(view)
  const allowed = settings.value?.allowedFields
  if (allowed)
    columnSettings.value = columnSettings.value.filter((column) => allowed.includes(column.key))
  restoreColumns()
}
function snapshot(): ViewSnapshot | null {
  const data = takeSnapshot()
  if (!data || !props.enhanced) return data
  return { ...data, settings: { ...settings.value, rowHeight: rowHeight.value } }
}

const { selectedRows, onSelectionChange, clearSelection, toggleRow, toggleAll } = useRowSelection(
  grid,
  (ids) => emit('selectionChange', ids),
)

const { exportSelected } = useSelectionCsv({
  schema: () => props.schema,
  columns: () => columns.value,
  selectedRows,
  canExport: () => canExport.value,
})

const { exporting, exportRows } = useTableExport({
  schema: () => props.schema,
  exportData: () => props.exportData,
  applied,
  sort,
  columnKeys: () => columns.value.map((column) => column.key),
  t,
})
const { sortDirection, isFreezeBoundary, onHeaderCommand } = useColumnMenu({
  columnSettings,
  sort,
  page,
  load: () => {
    saveOption('sort', sort.value)
    return load()
  },
  commit: configureColumns,
})

defineExpose({ reload: load, search, clearSelection })

// 表格重建（换 Schema、应用视图）时勾选随之丢失，通知使用方
watch(tableKey, () => emit('selectionChange', []))

// Schema 变化（换了对象或 revision 变了）时恢复默认视图并重新查询
watch(
  () => props.schema,
  (schema) => {
    resetFor(schema)
    columnSettings.value = defaultColumns(schema)
    settings.value = undefined
    setPreferenceKey(null)
    restoreOptions()
    restoreColumns()
    tableKey.value++
    warnSchemaProblems(schema)
    if (isSupportedSchemaVersion(schema.schemaVersion)) void load()
  },
  { immediate: true },
)
</script>

<template>
  <el-result
    v-if="!supported"
    icon="warning"
    :title="t('ui.kernel.schema_form.version_unsupported')"
  />
  <div v-else class="sf-table" :class="{ 'sf-table--enhanced': enhanced }">
    <slot
      name="filters"
      :drafts="drafts"
      :errors="errorTexts"
      :update="(next: FilterDraft[]) => (drafts = next)"
      :search="search"
      :reset="reset"
      :snapshot="snapshot"
      :apply-view="applyView"
      :rows="rows"
      :total="total"
      :applied="applied"
    >
      <SfFilterPanel
        v-model="drafts"
        :schema="schema"
        :errors="errorTexts"
        @search="search"
        @reset="reset"
      />
      <div v-if="enhanced" class="sf-table__views">
        <SfViewBar v-if="views" :views="views" :snapshot="snapshot" @apply="applyView" />
      </div>
    </slot>
    <div v-if="enhanced && $slots.selection" class="sf-table__toolbar sf-table__batch">
      <slot name="selection" :can-export="canExport" :export-selected="exportSelected" />
    </div>
    <div v-else class="sf-table__toolbar">
      <SfViewBar v-if="views && !enhanced" :views="views" :snapshot="snapshot" @apply="applyView" />
      <slot v-if="enhanced" name="toolbar" />
      <div v-else class="sf-table__toolbar-start tw:flex-1"><slot name="toolbar" /></div>
      <el-button
        v-if="canExport"
        :icon="enhanced ? Download : undefined"
        :loading="exporting"
        class="sf-table__export"
        @click="exportRows"
      >
        {{ t('common.action.export') }}
      </el-button>
      <slot name="afterExport" />
      <SfFieldPicker
        v-if="enhanced"
        :key="columnKey"
        :model-value="columnSettings"
        :schema="columnSchema"
        @update:model-value="configureColumns"
      />
      <SfColumnPicker v-else v-model="columnSettings" :schema="columnSchema" />
      <template v-if="enhanced">
        <SfTableViewTools
          :sort="sort"
          :sortable-fields="sortableFields"
          :row-height="rowHeight"
          :heights="heights"
          @update:sort="applyToolbarSort"
          @height="setHeight"
        />
        <div class="sf-table__logs"><slot name="toolbarEnd" /></div>
      </template>
    </div>
    <div v-if="$slots.afterToolbar" class="sf-table__notice"><slot name="afterToolbar" /></div>
    <SfTableGrid
      ref="gridView"
      :schema="schema"
      :table-key="tableKey"
      :enhanced="enhanced"
      :selectable="selectable"
      :rows="rows"
      :loading="loading"
      :columns="columns"
      :row-height="rowHeight"
      :row-pixels="heightPixels[rowHeight]"
      :heights="heights"
      :initial-sort="initialSort"
      :page="page"
      :page-size="pageSize"
      :sort-direction="sortDirection"
      :is-freeze-boundary="isFreezeBoundary"
      @sort-change="onSortChange"
      @selection-change="onSelectionChange"
      @column-resize="onColumnResize"
      @header-command="onHeaderCommand"
      @toggle-row="toggleRow"
      @toggle-all="toggleAll"
    >
      <template v-if="$slots.rowActions" #rowActions="{ row }">
        <slot name="rowActions" :row="row" />
      </template>
    </SfTableGrid>
    <el-pagination
      v-model:current-page="page"
      v-model:page-size="pageSize"
      :page-sizes="schema.pageSizes"
      :total="total"
      layout="total, sizes, prev, pager, next, jumper"
      background
      class="sf-table__pagination"
      @change="onPaginationChange"
    />
  </div>
</template>

<style scoped src="./SfTable.css"></style>
