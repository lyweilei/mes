<script setup lang="ts">
import { Download, List, Sort } from '@element-plus/icons-vue'
import SfSortConditions from './SfSortConditions.vue'
import {
  buildFilters,
  getFieldValue,
  checkListQuery,
  isSupportedSchemaVersion,
  type FieldError,
  type FilterCondition,
  type FilterDraft,
  type JsonValue,
  type ListColumn,
  type ListQueryRequest,
  type ListSchema,
  type RecordData,
  type SortSpec,
} from '@mes/shared'
import type { VxeTableInstance } from 'vxe-table'
import { computed, inject, provide, ref, shallowRef, useTemplateRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { saveFile } from '@/platform/api/download'
import { formatFieldValue } from '@/platform/schema-form/field-text'

import { notifyError } from '@/platform/api/errors'

import SfColumnHeader from './SfColumnHeader.vue'
import SfColumnPicker from './SfColumnPicker.vue'
import SfFieldPicker from './SfFieldPicker.vue'
import { useShellStore } from '@/platform/layout/shell.store'
import { ElMessage } from 'element-plus'
import SfFilterPanel from './SfFilterPanel.vue'
import SfSeqCell from './SfSeqCell.vue'
import SfTableCell from './SfTableCell.vue'
import SfViewBar from './SfViewBar.vue'
import {
  MIN_COLUMN_WIDTH,
  buildColumns,
  defaultColumns,
  fromTableSort,
  toTableSort,
} from './table-columns'
import { warnSchemaProblems } from './dev-checks'
import { useColumnMenu } from './use-column-menu'
import { useRowSelection } from './use-row-selection'
import { useTableExport } from './use-table-export'
import { useTableViewActions } from './use-table-view-actions'
import {
  REFERENCE_LOOKUP,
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
defineSlots<{
  filters?: (props: {
    drafts: FilterDraft[]
    errors: string[]
    update: (drafts: FilterDraft[]) => void
    search: () => Promise<void>
    reset: () => Promise<void>
    snapshot: () => ViewSnapshot | null
    applyView: (view: SavedView | null) => void
    rows: RecordData[]
    total: number
    applied: FilterCondition[]
  }) => unknown
  toolbar?: () => unknown
  afterExport?: () => unknown
  toolbarEnd?: () => unknown
  selection?: (props: { canExport: boolean; exportSelected: () => void }) => unknown
  rowActions?: (props: { row: RecordData }) => unknown
}>()

type Messages = Record<string, JsonValue>
const { t, locale } = useI18n()
provide(REFERENCE_LOOKUP, props.lookup ?? inject(REFERENCE_LOOKUP, undefined))

const supported = computed(() => isSupportedSchemaVersion(props.schema.schemaVersion))
const canExport = computed(() => props.schema.export.enabled && props.exportData !== undefined)

const drafts = shallowRef<FilterDraft[]>([])
const draftErrors = shallowRef<(FieldError | null)[]>([])
/** 已生效的条件：最近一次「查询」时提交的条件，翻页、排序、导出都用它 */
const applied = shallowRef<FilterCondition[]>([])
const sort = shallowRef<SortSpec[]>([])
const page = ref(1)
const pageSize = ref(20)
const rows = shallowRef<RecordData[]>([])
const total = ref(0)
const loading = ref(false)
const columnSettings = ref<ListColumn[]>([])
const tableKey = ref(0)
const grid = useTemplateRef<VxeTableInstance>('grid')

const columns = computed(() => buildColumns(props.schema, columnSettings.value, t))
const rowHeight = ref(36)
// 视图接口和已保存的个人设置使用旧档位值，渲染时映射为实际像素。
const heightPixels: Record<number, number> = { 32: 31, 36: 66, 44: 119 }
const heights = Object.keys(heightPixels).map(Number)
const hasFrozenColumns = computed(() => columns.value.some((column) => column.fixed === 'left'))
const initialSort = computed(() => toTableSort(sort.value))
const errorTexts = computed(() =>
  draftErrors.value.map((error) =>
    error ? t(error.messageKey, (error.args ?? {}) as Messages) : '',
  ),
)

/** 只采用最后一次请求的结果（快速翻页、连续查询时旧响应可能后到） */
let sequence = 0

async function load() {
  const request: ListQueryRequest = {
    filters: applied.value,
    page: page.value,
    pageSize: pageSize.value,
    ...(sort.value.length > 0 ? { sort: sort.value } : {}),
  }
  if (import.meta.env.DEV) {
    const problems = checkListQuery(props.schema, request)
    if (problems.length > 0) {
      console.warn(`[SfTable] ${props.schema.listCode} query problems`, problems)
    }
  }
  const current = ++sequence
  loading.value = true
  try {
    const response = await props.query(request)
    if (current === sequence) {
      rows.value = response.items
      total.value = response.total
    }
  } catch (error) {
    // 查询失败保留当前行，只提示；过期的请求失败不提示
    if (current === sequence) {
      notifyError(error, t)
    }
  } finally {
    if (current === sequence) {
      loading.value = false
    }
  }
}

/** 按筛选面板的条件从第一页查询；有条件的值不合法时只显示错误、不查询 */
function search(): Promise<void> {
  const { filters, errors } = buildFilters(props.schema, drafts.value)
  draftErrors.value = errors
  if (errors.some((error) => error !== null)) {
    return Promise.resolve()
  }
  applied.value = filters
  page.value = 1
  return load()
}

function reset(): Promise<void> {
  drafts.value = []
  return search()
}

function applyToolbarSort(next: SortSpec[]) {
  sort.value = next
  saveOption('sort', next)
  page.value = 1
  void load()
}

function onSortChange({ field, order }: { field: string; order: string | null }) {
  sort.value = fromTableSort(field, order)
  page.value = 1
  void load()
}

/** 已生效的每页条数：改条数时回到第一页 */
let appliedPageSize = 0

function onPaginationChange() {
  if (pageSize.value !== appliedPageSize) {
    appliedPageSize = pageSize.value
    page.value = 1
  }
  void load()
}

const settings = shallowRef<SavedView['settings']>()
const columnSchema = computed(() => {
  const keys = settings.value?.allowedFields
  if (!keys) return props.schema
  const fields = props.schema.fields.filter((field) => keys.includes(field.key))
  const columns = props.schema.columns.filter((column) => keys.includes(column.key))
  return {
    ...props.schema,
    fields,
    columns: columns.length ? columns : fields.slice(0, 1).map(({ key }) => ({ key })),
  }
})
const {
  snapshot: takeSnapshot,
  applyView: restoreView,
  onColumnResize,
} = useTableViewActions(
  () => props.schema,
  { drafts, draftErrors, applied, sort, page, columnSettings, tableKey },
  () => {
    restoreOptions()
    return load()
  },
)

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
  if (!props.enhanced) return
  const height = readOption('height')
  rowHeight.value = heights.includes(height) ? height : (settings.value?.rowHeight ?? 36)
  const saved = readOption('sort')
  if (!Array.isArray(saved)) return
  const available = new Set(sortableFields.value.map((field) => field.key))
  const valid = saved
    .filter(
      (item) => item && ['asc', 'desc'].includes(item.direction) && available.delete(item.field),
    )
    .slice(0, 5)
  if (!saved.length || valid.length) sort.value = valid
}
function setHeight(height: number) {
  rowHeight.value = height
  saveOption('height', height)
}

const shell = props.enhanced ? useShellStore() : undefined
const columnKey = ref('')
let columnVersion = 0
function setPreferenceKey(view: SavedView | null) {
  const user = shell?.user
  columnKey.value = user
    ? [
        'table-columns',
        user.tenantId,
        user.userId,
        props.schema.listCode,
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
      for (const key of props.newDefaultFields ?? []) {
        if (remaining.has(key) && !saved.knownFields?.includes(key)) valid.push({ key })
      }
      columnSettings.value = valid
    }
  } catch {
    /* 本地偏好不可用时沿用视图定义 */
  }
}
function configureColumns(next: ListColumn[]) {
  columnSettings.value = next
  if (!columnKey.value) return
  try {
    localStorage.setItem(
      columnKey.value,
      JSON.stringify({
        version: columnVersion,
        columns: next,
        knownFields: props.newDefaultFields,
      }),
    )
  } catch {
    ElMessage.warning(t('ui.kernel.schema_table.column.storage_error'))
  }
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

// 跨页勾选可能不符合当前筛选条件，按勾选快照导出可见字段。
function exportSelected(): void {
  const fields = columns.value.filter((column) => column.field.exportable !== false)
  const rows = selectedRows()
  if (!canExport.value || !fields.length || !rows.length) return
  function quote(value: string): string {
    const safe = /^\s*[=+@-]/.test(value) ? "'" + value : value
    return '"' + safe.replaceAll('"', '""') + '"'
  }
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
  const data = new Blob(['\uFEFF', lines.join('\r\n')], { type: 'text/csv;charset=utf-8' })
  saveFile({ data, status: 200 }, props.schema.listCode + '.csv')
}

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
})

/** 序号：跨页连续 */
function rowNumber(index: number): number {
  return (page.value - 1) * pageSize.value + index + 1
}

defineExpose({ reload: load, search, clearSelection })

// 表格重建（换 Schema、应用视图）时勾选随之丢失，通知使用方
watch(tableKey, () => emit('selectionChange', []))

// Schema 变化（换了对象或 revision 变了）时恢复默认视图并重新查询
watch(
  () => props.schema,
  (schema) => {
    drafts.value = []
    draftErrors.value = []
    applied.value = []
    sort.value = [...(schema.defaultSort ?? [])]
    page.value = 1
    pageSize.value = schema.defaultPageSize
    appliedPageSize = schema.defaultPageSize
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
        <el-popover
          trigger="click"
          placement="bottom-start"
          :width="450"
          :offset="4"
          :show-arrow="false"
          :popper-style="{ padding: 0 }"
        >
          <template #reference>
            <el-button class="sort-trigger" text :icon="Sort" :disabled="!sortableFields.length">
              <span v-if="sort.length" class="sort-count">{{ sort.length }}</span>{{
                t('ui.kernel.schema_table.action.sort')
              }}
            </el-button>
          </template>
          <div class="sort-picker">
            <header>{{ t('ui.kernel.schema_table.sort.title') }}</header>
            <section>
              <SfSortConditions
                :fields="sortableFields"
                :model-value="sort"
                @update:model-value="applyToolbarSort"
              />
            </section>
          </div>
        </el-popover>
        <el-dropdown
          trigger="click"
          placement="bottom-start"
          :show-arrow="false"
          :offset="4"
          @command="setHeight"
        >
          <el-button class="height-trigger" text>
            <svg width="16" height="16" viewBox="0 0 16 16" aria-hidden="true">
              <path
                d="M4 2v12M1 5l3-3 3 3M1 11l3 3 3-3M9 2h6M9 14h6"
                fill="none"
                stroke="currentColor"
              />
              <rect
                x="9"
                :y="8 - (heights.indexOf(rowHeight) + 1) * 1.5"
                width="6"
                :height="(heights.indexOf(rowHeight) + 1) * 3"
                fill="currentColor"
              />
            </svg>
            {{ t('ui.kernel.schema_table.action.row_height') }}
          </el-button>
          <template #dropdown>
            <el-dropdown-menu class="height-menu">
              <el-dropdown-item
                v-for="(height, i) in heights"
                :key="height"
                :command="height"
                :data-height="height"
                :class="{ 'chosen-height': rowHeight === height }"
              >
                <svg width="16" height="16" viewBox="0 0 16 16" aria-hidden="true">
                  <path
                    d="M4 2v12M1 5l3-3 3 3M1 11l3 3 3-3M9 2h6M9 14h6"
                    fill="none"
                    stroke="currentColor"
                  />
                  <rect
                    x="9"
                    :y="8 - (i + 1) * 1.5"
                    width="6"
                    :height="(i + 1) * 3"
                    fill="currentColor"
                  />
                </svg>
                {{ t('ui.kernel.schema_table.view.height_' + height) }}
              </el-dropdown-item>
            </el-dropdown-menu>
          </template>
        </el-dropdown>
        <div class="sf-table__logs"><slot name="toolbarEnd" /></div>
      </template>
    </div>
    <div :class="enhanced ? 'sf-table__viewport' : 'tw:contents'">
      <vxe-table
        ref="grid"
        :key="`${schema.listCode}:${schema.revision}:${tableKey}`"
        :height="enhanced ? 'auto' : undefined"
        :cell-config="enhanced ? { height: heightPixels[rowHeight] } : undefined"
        :header-cell-config="enhanced ? { height: 40 } : undefined"
        :data="rows"
        :loading="loading"
        :row-config="{ keyField: 'id', isHover: true }"
        :checkbox-config="{ reserve: true, highlight: enhanced }"
        :column-config="{ resizable: true }"
        :sort-config="{ remote: true, trigger: 'default', defaultSort: initialSort }"
        :empty-text="t('common.state.empty')"
        :border="enhanced ? 'inner' : true"
        show-overflow
        class="sf-table__grid"
        :class="{
          'has-frozen-columns': enhanced && hasFrozenColumns,
          'compact-rows': enhanced && rowHeight === heights[0],
        }"
        @sort-change="onSortChange"
        @checkbox-change="onSelectionChange"
        @checkbox-all="onSelectionChange"
        @column-resizable-change="onColumnResize"
      >
        <vxe-column
          v-if="selectable"
          type="checkbox"
          :width="enhanced ? 44 : 48"
          fixed="left"
          align="center"
        >
          <template v-if="enhanced" #checkbox="{ row, $rowIndex, checked, indeterminate }">
            <el-checkbox
              v-if="!row"
              :model-value="checked"
              :indeterminate="indeterminate"
              @change="toggleAll(Boolean($event))"
            />
            <SfSeqCell
              v-else
              :no="rowNumber($rowIndex)"
              :checked="checked"
              @change="toggleRow(row as RecordData, $event)"
            />
          </template>
        </vxe-column>
        <vxe-column
          v-for="column in columns"
          :key="column.key"
          :field="column.key"
          :title="column.title"
          :width="column.width"
          :min-width="column.width ? undefined : enhanced ? 168 : MIN_COLUMN_WIDTH"
          :fixed="column.fixed"
          :sortable="column.sortable && !enhanced"
          :align="column.align"
        >
          <template v-if="enhanced" #header>
            <SfColumnHeader
              :field-type="column.field.type"
              :title="column.title"
              :sortable="column.sortable"
              :direction="sortDirection(column.key)"
              :frozen="isFreezeBoundary(column.key)"
              @command="onHeaderCommand(column.key, $event)"
            />
          </template>
          <template #default="{ row }">
            <SfTableCell :field="column.field" :row="row" />
          </template>
        </vxe-column>
        <vxe-column
          v-if="$slots.rowActions"
          :title="t('common.label.actions')"
          fixed="right"
          :width="enhanced ? 216 : undefined"
          :min-width="MIN_COLUMN_WIDTH"
        >
          <template v-if="enhanced" #header>
            <span class="tw:flex tw:items-center tw:gap-1">
              <el-icon aria-hidden="true"><List /></el-icon>
              {{ t('common.label.actions') }}
            </span>
          </template>
          <template #default="{ row }">
            <slot name="rowActions" :row="row" />
          </template>
        </vxe-column>
      </vxe-table>
    </div>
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

<style scoped>
@reference '../../app/styles/index.css';

.sf-table__toolbar {
  @apply tw:flex tw:items-center tw:m-[var(--el-component-size-small)_0];
}

.sf-table__pagination {
  @apply tw:justify-end tw:mt-[var(--el-component-size-small)];
}

.sf-table--enhanced {
  --vxe-ui-table-row-checkbox-checked-background-color: color-mix(
    in srgb,
    var(--mes-link-color) 8%,
    var(--el-bg-color)
  );
  @apply tw:flex tw:flex-1 tw:flex-col;
}

.sf-table__viewport {
  @apply tw:min-h-[140px] tw:flex-1 tw:overflow-hidden;
  border: 1px solid var(--el-border-color-light);
  border-radius: var(--mes-radius-md);
}

.sf-table__viewport .sf-table__grid {
  --vxe-ui-table-header-background-color: var(--el-fill-color-light);
  --vxe-ui-table-border-color: var(--el-border-color-light);
  --vxe-ui-table-row-hover-background-color: var(--el-fill-color-light);
  --vxe-ui-table-current-cell-padding: 12px;
  --vxe-ui-table-resizable-line-color: transparent;
  font-size: var(--el-font-size-base);
  color: var(--el-text-color-primary);
}

.sf-table__viewport .compact-rows :deep(.vxe-body--column > .vxe-cell) {
  padding-block: 0;
  align-items: center;
}

.sf-table__viewport :deep(.vxe-header--column) {
  font-weight: 400;
  color: var(--el-text-color-regular);
  box-shadow: inset -1px 0 var(--el-border-color-light);
}

/* 固定区覆盖整个表身，分界线不占列宽，也不拦截拖动列宽。 */
.has-frozen-columns :deep(.vxe-table--fixed-left-wrapper)::after,
.has-frozen-columns:not(.is--scroll-x)::after {
  content: '';
  position: absolute;
  inset-block: 0;
  z-index: 3;
  width: 2px;
  background: var(--el-border-color);
  pointer-events: none;
}

.has-frozen-columns :deep(.vxe-table--fixed-left-wrapper)::after {
  right: 0;
}

.has-frozen-columns:not(.is--scroll-x)::after {
  display: none;
}

/* 列宽未超出视口时，vxe 不渲染固定区，改用最后一个冻结表头定位。 */
@supports (left: anchor(right)) {
  .has-frozen-columns:not(.is--scroll-x) {
    anchor-scope: --frozen-column;
  }

  .has-frozen-columns:not(.is--scroll-x) :deep(.vxe-header--column:has(.is-freeze-boundary)) {
    anchor-name: --frozen-column;
  }

  .has-frozen-columns:not(.is--scroll-x)::after {
    display: block;
    position-anchor: --frozen-column;
    left: anchor(right, -2px);
    transform: translateX(-100%);
  }
}

.sf-table__viewport :deep(.vxe-table--fixed-right-wrapper) {
  border-left: 1px solid var(--el-border-color-light);
  box-shadow: var(--el-box-shadow-light);
}

.sf-table__viewport :deep(.vxe-body--column .el-button + .el-button) {
  margin-left: 8px;
}

.sf-table__viewport :deep(.vxe-body--column .el-button.is-link) {
  color: var(--mes-link-color);
}

.sf-table__views {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-top: 12px;
}

.sf-table__logs {
  display: flex;
  margin-left: auto;
  gap: 8px;
}

.sf-table--enhanced .sf-table__toolbar {
  flex-wrap: wrap;
  gap: 8px;
  border-top: 1px solid var(--el-border-color-light);
  padding-top: 16px;
  margin: 16px 0 12px;
}

.sf-table--enhanced .sf-table__toolbar :deep(.el-button),
.sf-table--enhanced .sf-table__toolbar :deep(.import-button) {
  margin-left: 0;
}

.sf-table--enhanced .sf-table__toolbar :deep(.el-button.is-text) {
  padding-inline: 10px;
  color: var(--el-text-color-primary);
}

.sf-table--enhanced .sf-table__toolbar :deep(.el-button:not(.is-text)) {
  padding-inline: 16px;
  margin-right: 8px;
}

.sort-count,
.height-trigger svg,
.height-menu svg {
  margin-right: var(--mes-space-1);
}
.sort-picker header {
  padding: var(--mes-space-3) var(--mes-space-5);
  border-bottom: 1px solid var(--el-border-color-light);
}
.sort-picker section {
  padding: var(--mes-space-4) var(--mes-space-5);
}
.height-menu :deep(.el-dropdown-menu__item) {
  padding: var(--mes-space-2) var(--mes-space-3);
  margin: var(--mes-space-1);
  border-radius: var(--el-border-radius-base);
}
.height-menu :deep(.chosen-height),
.sf-table--enhanced .sf-table__toolbar :deep(.el-button.is-text[aria-expanded='true']) {
  color: var(--el-color-primary);
  background: var(--el-fill-color-light);
}
.sf-table--enhanced .sf-table__pagination {
  margin-top: 16px;
}
</style>
