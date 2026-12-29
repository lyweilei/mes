<script setup lang="ts">
import { ArrowDown, ArrowUp, Brush, FolderChecked, Search } from '@element-plus/icons-vue'
import { ElMessage } from 'element-plus'
import {
  buildFilters,
  filterOperatorsOf,
  isFilterComplete,
  isValuelessOperator,
  type FilterOperator,
  type JsonValue,
} from '@mes/shared'
import type { FieldOption, FilterCondition, FilterDraft, ListSchema, RecordData } from '@mes/shared'
import { computed, ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { notifyError } from '@/platform/api/errors'
import { optionLabel } from '@/platform/schema-form/field-text'
import SfFilterValue from './SfFilterValue.vue'
import SfQueryFieldsConfig from './SfQueryFieldsConfig.vue'
import { useGroupCounts } from './use-group-counts'
import { useQueryFields } from './use-query-fields'
import type { QuickQuery } from './use-quick-query'
import { operatorLabelKey } from './table-columns'
import SfViewBar from './SfViewBar.vue'
import type { ListQueryFn, SavedView, TableViews, ViewSnapshot } from './types'

const props = withDefaults(
  defineProps<{
    /** 快捷查询状态（useQuickQuery），页面据此叠加列表 / 导出请求的条件 */
    quick: QuickQuery
    schema: ListSchema
    views?: TableViews
    /** 未叠加快捷查询的原始列表查询（统计分组数量、候选查询用） */
    query: ListQueryFn
    /** 分组字段（选项显示为带数量的标签行）；不给则没有标签行 */
    groupField?: string
    groupLabel?: (option: FieldOption) => string
    /** 给了标题时，编码字段前多一个「按编码选择」项（按名称远程搜索） */
    codeLookupTitle?: string
    drafts: FilterDraft[]
    errors: string[]
    rows: RecordData[]
    total: number
    applied: FilterCondition[]
    update: (drafts: FilterDraft[]) => void
    search: () => Promise<void>
    reset: () => Promise<void>
    snapshot: () => ViewSnapshot | null
    applyView: (view: SavedView | null) => void
  }>(),
  { views: undefined, groupField: '', groupLabel: undefined, codeLookupTitle: undefined },
)
const { t } = useI18n()
const { applied: active, group: selectedGroup } = props.quick
const quickDrafts = shallowRef<FilterDraft[]>([...active.value])
const expanded = ref(false)
const group = ref(props.groupField)
const types = computed(
  () => props.schema.fields.find((field) => field.key === group.value)?.options ?? [],
)
const counts = useGroupCounts(
  {
    get rows() {
      return props.rows
    },
    get total() {
      return props.total
    },
    get applied() {
      return props.quick.combine()
    },
    query: (request) =>
      props.query({ ...request, filters: [...props.applied, ...(request.filters ?? [])] }),
  },
  group,
  types,
)
const options = shallowRef<RecordData[]>([])
const searching = ref(false)
const { fields, enabled, shown, save, move } = useQueryFields(
  () => props.schema,
  expanded,
  props.codeLookupTitle,
)
function toggle(key: string) {
  const item = fields.value.find((f) => f.key === key)
  if (!item) return
  save(fields.value.map((f) => (f === item ? { ...f, visible: !f.visible } : f)))
  if (!item.visible) {
    if (enabled.value.findIndex((f) => f.key === key) >= 3) expanded.value = true
    return
  }
  const operators = isValuelessOperator(item.operator)
    ? filterOperatorsOf(item.field)
    : [item.operator]
  const matches = (d: FilterDraft) => d.field === item.field.key && operators.includes(d.operator)
  quickDrafts.value = quickDrafts.value.filter((d) => !matches(d))
  if (!props.quick.hide(matches)) ElMessage.error(t('ui.kernel.schema_table.query.storage_error'))
  if (active.value.some(matches)) {
    active.value = active.value.filter((d) => !matches(d))
    void props.search()
  }
}
function valueOfField(field: string, operator: FilterOperator) {
  return quickDrafts.value.find((d) => d.field === field && d.operator === operator)?.value
}

function read(field: string, operator: 'eq' | 'contains' = 'eq') {
  const draft = quickDrafts.value.find((item) => item.field === field && item.operator === operator)
  return typeof draft?.value === 'string' ? draft.value : ''
}

function set(field: string, operator: FilterOperator, value?: JsonValue) {
  const next = quickDrafts.value.filter(
    (item) => item.field !== field || item.operator !== operator,
  )
  if (isFilterComplete({ field, operator, value })) next.push({ field, operator, value })
  quickDrafts.value = next
}
function setPresence(field: string, operator?: FilterOperator) {
  const next = quickDrafts.value.filter((d) => d.field !== field)
  if (operator) next.push({ field, operator })
  quickDrafts.value = next
}

function choose(type: string) {
  submit(false, type)
}

let lookupId = 0
async function lookup(keyword: string) {
  const id = ++lookupId
  searching.value = true
  try {
    const result = await props.query({
      page: 1,
      pageSize: 20,
      filters: keyword ? [{ field: 'name', operator: 'contains', value: keyword }] : [],
    })
    if (id === lookupId) options.value = result.items
  } catch (error) {
    if (id === lookupId) notifyError(error, t)
  } finally {
    if (id === lookupId) searching.value = false
  }
}

function submit(persist = false, type?: string) {
  const { filters, errors } = buildFilters(props.schema, quickDrafts.value)
  if (errors.some(Boolean)) {
    expanded.value = true
    ElMessage.warning(t('ui.kernel.schema_table.query.invalid'))
    return
  }
  if (persist) {
    if (!props.quick.persist(filters)) {
      ElMessage.error(t('ui.kernel.schema_table.query.storage_error'))
      return
    }
    ElMessage.success(t('common.message.saved'))
  }
  if (type !== undefined)
    selectedGroup.value = type ? { field: group.value, operator: 'eq', value: type } : undefined
  active.value = filters
  void props.search()
}
function apply(view: SavedView | null) {
  group.value = view?.settings ? (view.settings.groupField ?? '') : props.groupField
  selectedGroup.value = undefined
  expanded.value = false
  props.applyView(view)
}
</script>

<template>
  <SfViewBar
    tabs
    :schema="schema"
    :group="group"
    :default-group="groupField"
    :views="views"
    :snapshot="snapshot"
    @apply="apply"
  />
  <div v-if="types.length" class="sf-query-types">
    <button type="button" :aria-pressed="!selectedGroup" @click="choose('')">
      {{ t('ui.kernel.schema_table.view.all') }}
    </button>
    <button
      v-for="type in types"
      :key="type.value"
      type="button"
      :aria-pressed="selectedGroup?.value === type.value"
      @click="choose(type.value)"
    >
      {{ groupLabel ? groupLabel(type) : optionLabel(t, type) }}
      <span>{{ counts[type.value] ?? '–' }}</span>
    </button>
  </div>
  <div class="sf-query">
    <div class="query-fields">
      <label v-for="item in shown" :key="item.key" :data-query="item.key">
        <span :title="item.title">{{ item.title }}</span>
        <el-select
          v-if="item.key === '$code'"
          clearable
          filterable
          remote
          :remote-method="lookup"
          :loading="searching"
          :placeholder="t('common.placeholder.select')"
          :model-value="read('code') || undefined"
          @visible-change="(visible: boolean) => visible && lookup('')"
          @update:model-value="set('code', 'eq', $event)"
        >
          <el-option
            v-for="row in options"
            :key="row.id"
            :label="row.values.code + ' · ' + row.values.name"
            :value="String(row.values.code)"
          />
        </el-select>
        <el-input
          v-else-if="item.type === 'text' && item.operator === 'contains'"
          clearable
          :data-key="item.key"
          :placeholder="t('ui.kernel.schema_table.query.input', { field: item.title })"
          :model-value="read(item.key, 'contains')"
          @update:model-value="set(item.key, 'contains', $event)"
          @keyup.enter="submit()"
        />
        <el-select
          v-else-if="isValuelessOperator(item.operator)"
          clearable
          :model-value="quickDrafts.find((d) => d.field === item.key)?.operator"
          @update:model-value="setPresence(item.key, $event)"
        >
          <el-option
            v-for="op in filterOperatorsOf(item.field)"
            :key="op"
            :value="op"
            :label="t(operatorLabelKey(op))"
          />
        </el-select>
        <SfFilterValue
          v-else
          :field="item.field"
          :operator="item.operator"
          :model-value="valueOfField(item.key, item.operator)"
          @update:model-value="set(item.key, item.operator, $event)"
        />
      </label>
    </div>
    <div class="search-buttons">
      <el-button type="primary" :icon="Search" @click="submit()">
        <span v-if="active.length" class="query-count">{{ active.length }}</span>{{
          t('common.action.search')
        }}
      </el-button>
      <el-button :icon="FolderChecked" :title="t('common.action.save')" @click="submit(true)" />
      <el-button
        :icon="Brush"
        :title="t('ui.kernel.schema_table.query.clear')"
        @click="quickDrafts = []"
      />
      <SfQueryFieldsConfig :fields="fields" @toggle="toggle" @move="move" />
    </div>
  </div>
  <div v-if="enabled.length > 3" class="filter-edge">
    <button
      type="button"
      :aria-expanded="expanded"
      :title="t('ui.kernel.schema_table.query.advanced')"
      @click="expanded = !expanded"
    >
      <el-icon><ArrowUp v-if="expanded" /><ArrowDown v-else /></el-icon>
    </button>
  </div>
</template>

<style scoped src="./SfQueryFilters.css"></style>
