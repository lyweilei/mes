<script setup lang="ts">
import { ArrowDown, ArrowUp, Brush, FolderChecked, Search } from '@element-plus/icons-vue'
import MaterialQueryFields from './MaterialQueryFields.vue'
import type { MaterialQuery } from './use-material-query'
import { ElMessage } from 'element-plus'
import {
  buildFilters,
  filterOperatorsOf,
  isFilterComplete,
  isValuelessOperator,
  type FilterOperator,
  type JsonValue,
} from '@mes/shared'
import { useMaterialCounts } from './use-material-counts'
import type { FilterCondition, FilterDraft, ListSchema, RecordData } from '@mes/shared'
import { computed, ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { notifyError } from '@/platform/api/errors'
import { fieldLabel, optionLabel } from '@/platform/schema-form/field-text'
import { useShellStore } from '@/platform/layout/shell.store'
import SfFilterValue from '@/platform/schema-table/SfFilterValue.vue'
import { operatorLabelKey } from '@/platform/schema-table/table-columns'
import SfViewBar from '@/platform/schema-table/SfViewBar.vue'
import type {
  ListQueryFn,
  SavedView,
  TableViews,
  ViewSnapshot,
} from '@/platform/schema-table/types'

const props = defineProps<{
  quick: MaterialQuery
  schema: ListSchema
  views: TableViews
  query: ListQueryFn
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
}>()
const { t } = useI18n()
const { applied: active, group: selectedGroup } = props.quick
const drafts = shallowRef<FilterDraft[]>([...active.value])
const expanded = ref(false)
const group = ref('materialType')
const types = computed(
  () => props.schema.fields.find((field) => field.key === group.value)?.options ?? [],
)
const counts = useMaterialCounts(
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
const user = useShellStore().user
const storageKey =
  user && ['material-query', user.tenantId, user.userId, props.schema.listCode].join(':')
type Preference = { key: string; visible: boolean }
function preferences(): Preference[] {
  if (!storageKey) return []
  try {
    const saved = JSON.parse(localStorage.getItem(storageKey) ?? '[]')
    return Array.isArray(saved)
      ? saved.filter((item) => typeof item?.key === 'string' && typeof item.visible === 'boolean')
      : []
  } catch {
    return []
  }
}
const order = ref(preferences())
const fields = computed(() => {
  const available = props.schema.fields.flatMap((field) => {
    const ops = filterOperatorsOf(field)
    const operator =
      field.type === 'text' && ops.includes('contains')
        ? 'contains'
        : field.options && ops.includes('in')
          ? 'in'
          : (ops.find((op) => !isValuelessOperator(op)) ?? ops[0])
    if (!operator) return []
    const item = { key: field.key, title: fieldLabel(t, field), field, type: field.type, operator }
    return field.key === 'code' && ops.includes('eq') && operator !== 'eq'
      ? [
          {
            ...item,
            key: '$material',
            title: t('ui.basedata.material.title'),
            operator: 'eq' as const,
          },
          item,
        ]
      : [item]
  })
  const byKey = new Map(available.map((item) => [item.key, item]))
  const sorted = order.value.flatMap((pref) => {
    const item = byKey.get(pref.key)
    byKey.delete(pref.key)
    return item ? [{ ...item, visible: pref.visible }] : []
  })
  return [...sorted, ...Array.from(byKey.values(), (item) => ({ ...item, visible: true }))]
})
const enabled = computed(() => fields.value.filter((item) => item.visible))
const shown = computed(() => (expanded.value ? enabled.value : enabled.value.slice(0, 3)))
function save(next: Preference[]) {
  order.value = next.map(({ key, visible }) => ({ key, visible }))
  if (storageKey) {
    try {
      localStorage.setItem(storageKey, JSON.stringify(order.value))
    } catch {
      /* 浏览器禁用存储时仅在当前页面生效 */
    }
  }
}
function move(from: string, to: string) {
  const next = [...fields.value]
  const index = next.findIndex((item) => item.key === from)
  const target = next.findIndex((item) => item.key === to)
  if (index < 0 || target < 0) return
  next.splice(target, 0, ...next.splice(index, 1))
  save(next)
}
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
  drafts.value = drafts.value.filter((d) => !matches(d))
  if (!props.quick.hide(matches)) ElMessage.error(t('ui.basedata.material.filter.storage_error'))
  if (active.value.some(matches)) {
    active.value = active.value.filter((d) => !matches(d))
    void props.search()
  }
}
function valueOfField(field: string, operator: FilterOperator) {
  return drafts.value.find((d) => d.field === field && d.operator === operator)?.value
}

function read(field: string, operator: 'eq' | 'contains' = 'eq') {
  const draft = drafts.value.find((item) => item.field === field && item.operator === operator)
  return typeof draft?.value === 'string' ? draft.value : ''
}

function set(field: string, operator: FilterOperator, value?: JsonValue) {
  const next = drafts.value.filter((item) => item.field !== field || item.operator !== operator)
  if (isFilterComplete({ field, operator, value })) next.push({ field, operator, value })
  drafts.value = next
}
function setPresence(field: string, operator?: FilterOperator) {
  const next = drafts.value.filter((d) => d.field !== field)
  if (operator) next.push({ field, operator })
  drafts.value = next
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
  const { filters, errors } = buildFilters(props.schema, drafts.value)
  if (errors.some(Boolean)) {
    expanded.value = true
    ElMessage.warning(t('ui.basedata.material.filter.invalid'))
    return
  }
  if (persist) {
    if (!props.quick.persist(filters)) {
      ElMessage.error(t('ui.basedata.material.filter.storage_error'))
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
  group.value = view?.settings ? (view.settings.groupField ?? '') : 'materialType'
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
    :views="views"
    :snapshot="snapshot"
    @apply="apply"
  />
  <div v-if="types.length" class="material-types">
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
      {{
        group === 'materialType'
          ? t('ui.basedata.material.filter.' + type.value)
          : optionLabel(t, type)
      }}
      <span>{{ counts[type.value] ?? '–' }}</span>
    </button>
  </div>
  <div class="material-search">
    <div class="query-fields">
      <label v-for="item in shown" :key="item.key" :data-query="item.key">
        <span :title="item.title">{{ item.title }}</span>
        <el-select
          v-if="item.key === '$material'"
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
          :placeholder="t('ui.basedata.material.filter.input', { field: item.title })"
          :model-value="read(item.key, 'contains')"
          @update:model-value="set(item.key, 'contains', $event)"
          @keyup.enter="submit()"
        />
        <el-select
          v-else-if="isValuelessOperator(item.operator)"
          clearable
          :model-value="drafts.find((d) => d.field === item.key)?.operator"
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
        :title="t('ui.basedata.material.filter.clear')"
        @click="drafts = []"
      />
      <MaterialQueryFields :fields="fields" @toggle="toggle" @move="move" />
    </div>
  </div>
  <div v-if="enabled.length > 3" class="filter-edge">
    <button
      type="button"
      :aria-expanded="expanded"
      :title="t('ui.basedata.material.filter.advanced')"
      @click="expanded = !expanded"
    >
      <el-icon><ArrowUp v-if="expanded" /><ArrowDown v-else /></el-icon>
    </button>
  </div>
</template>

<style scoped>
.material-types,
.search-buttons {
  display: flex;
  align-items: center;
  gap: 16px;
  font-size: var(--el-font-size-base);
}
.view-tabs + .material-search {
  margin-top: 12px;
}
.material-types {
  margin: 12px 0;
  flex-wrap: wrap;
  row-gap: 6px;
}
.material-types > button {
  appearance: none;
  border: none;
  outline: none;
  box-shadow: none;
  font: inherit;
  display: flex;
  gap: 8px;
  align-items: center;
  border-radius: 999px;
  background: var(--el-fill-color-light);
  padding: 0 16px;
  height: 30px;
  font-size: var(--el-font-size-base);
  color: var(--el-text-color-regular);
  cursor: pointer;
}
.material-types > button:focus-visible {
  outline: 2px solid var(--el-color-primary);
  outline-offset: 2px;
}
.material-types button[aria-pressed='true'],
.material-types button:hover {
  color: var(--el-color-primary);
  background: color-mix(in srgb, var(--el-color-primary) 14%, var(--el-bg-color));
}
.material-types button[aria-pressed='true'] {
  font-weight: 600;
}
.material-search {
  container: material-search / inline-size;
  display: flex;
  align-items: flex-start;
  flex-wrap: wrap;
  gap: var(--mes-space-4) var(--mes-space-5);
  font-size: var(--el-font-size-base);
}
.query-fields {
  flex: 1 1 280px;
  min-width: 0;
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  align-items: start;
  max-height: 48vh;
  overflow: auto;
  gap: var(--mes-space-4) var(--mes-space-5);
}
.query-fields label {
  display: grid;
  grid-template-columns: min(32%, 92px) minmax(0, 1fr);
  align-items: center;
  min-width: 0;
  gap: var(--mes-space-3);
}
.query-fields label > span {
  text-align: right;
  line-height: 1.15;
  overflow-wrap: anywhere;
}
.query-fields :deep(.el-input),
.query-fields :deep(.el-select) {
  width: 100%;
  min-width: 0;
}
.material-search :deep(.sf-filter-value--range) {
  min-width: 0;
  gap: var(--mes-space-1);
}
.material-search :deep(.sf-filter-value--range .el-input) {
  min-width: 0;
  flex: 1;
}
.search-buttons {
  gap: var(--mes-space-3);
  margin-left: auto;
}
.query-count {
  margin-right: var(--mes-space-3);
}
.search-buttons :deep(.el-button) {
  margin: 0;
}
.search-buttons :deep(.el-button:not(.el-button--primary)) {
  padding: 0;
  width: 32px;
}
@container material-search (max-width: 930px) {
  .query-fields {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}
@container material-search (max-width: 700px) {
  .query-fields {
    grid-template-columns: minmax(0, 1fr);
  }
}
.filter-edge {
  position: relative;
  display: flex;
  justify-content: center;
  height: 0;
  top: 16px;
  z-index: 1;
}
.filter-edge button {
  display: flex;
  align-items: center;
  justify-content: center;
  transform: translateY(-50%);
  cursor: pointer;
  width: 40px;
  height: 14px;
  color: var(--el-text-color-regular);
  background: var(--el-bg-color);
  border: 1px solid var(--el-border-color-light);
  border-radius: 10px;
}
</style>
