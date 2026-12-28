<script setup lang="ts">
import {
  buildFilters,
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

import { notifyError } from '@/platform/api/errors'

import SfColumnHeader from './SfColumnHeader.vue'
import SfColumnPicker from './SfColumnPicker.vue'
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
}>()
const emit = defineEmits<{ selectionChange: [ids: string[]] }>()
defineSlots<{
  toolbar?: () => unknown
  rowActions?: (props: { row: RecordData }) => unknown
}>()

type Messages = Record<string, JsonValue>
const { t } = useI18n()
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

const { snapshot, applyView, onColumnResize } = useTableViewActions(
  () => props.schema,
  { drafts, draftErrors, applied, sort, page, columnSettings, tableKey },
  load,
)

const { onSelectionChange, clearSelection, toggleRow, toggleAll } = useRowSelection(grid, (ids) =>
  emit('selectionChange', ids),
)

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
  load,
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
  <div v-else class="sf-table">
    <SfFilterPanel
      v-model="drafts"
      :schema="schema"
      :errors="errorTexts"
      @search="search"
      @reset="reset"
    />
    <div class="sf-table__toolbar">
      <SfViewBar v-if="views" :views="views" :snapshot="snapshot" @apply="applyView" />
      <div class="sf-table__toolbar-start tw:flex-1"><slot name="toolbar" /></div>
      <el-button v-if="canExport" :loading="exporting" class="sf-table__export" @click="exportRows">
        {{ t('common.action.export') }}
      </el-button>
      <SfColumnPicker v-model="columnSettings" :schema="schema" />
    </div>
    <vxe-table
      ref="grid"
      :key="`${schema.listCode}:${schema.revision}:${tableKey}`"
      :data="rows"
      :loading="loading"
      :row-config="{ keyField: 'id', isHover: true }"
      :checkbox-config="{ reserve: true }"
      :column-config="{ resizable: true }"
      :sort-config="{ remote: true, trigger: 'default', defaultSort: initialSort }"
      :empty-text="t('common.state.empty')"
      border
      show-overflow
      class="sf-table__grid"
      @sort-change="onSortChange"
      @checkbox-change="onSelectionChange"
      @checkbox-all="onSelectionChange"
      @column-resizable-change="onColumnResize"
    >
      <vxe-column v-if="selectable" type="checkbox" :width="enhanced ? 56 : 48" fixed="left">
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
        :min-width="column.width ? undefined : MIN_COLUMN_WIDTH"
        :fixed="column.fixed"
        :sortable="column.sortable && !enhanced"
        :align="column.align"
      >
        <template v-if="enhanced" #header>
          <SfColumnHeader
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
        :min-width="MIN_COLUMN_WIDTH"
      >
        <template #default="{ row }">
          <slot name="rowActions" :row="row" />
        </template>
      </vxe-column>
    </vxe-table>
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
</style>
