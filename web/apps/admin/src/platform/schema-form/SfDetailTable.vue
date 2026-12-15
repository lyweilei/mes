<script setup lang="ts">
import {
  cloneJson,
  createDetailRow,
  getFieldValue,
  isEmptyValue,
  setFieldValue,
  type FormDetail,
  type FormFieldSchema,
  type JsonValue,
} from '@mes/shared'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import type { LookupItem } from '@/platform/schema-table/types'

import { quantityRule, roundByRule } from './detail-quantity'
import { alignKeys, applyPick, lookupExtra as resolveExtra } from './detail-paths'
import { fieldLabel, formatFieldValue, isEditableType } from './field-text'
import SfFieldControl from './SfFieldControl.vue'
import SfReferenceSelect from './SfReferenceSelect.vue'

/**
 * 明细子表（契约 §4.4、ADR 0057）：行内编辑、增删、调序；引用列带出（fill）与依赖（params）、
 * 数量列按单位即时舍入。行值整体经 v-model 交给 SfForm，保存按行 id 对比由服务端完成。
 */
const props = defineProps<{
  detail: FormDetail
  /** 整张表单只读（mode = view） */
  readonly?: boolean
  /** 表头当前值，路径不带 row. 前缀的引用从这里取 */
  headerValues: Record<string, JsonValue>
  /** 行 id → 列键 → 引用显示文本（记录数据的 detailDisplay[子表键]） */
  display?: Record<string, Record<string, string | string[]>> | null
  /** 行 id → 列键 → 引用记录的属性（detailAttrs[子表键]） */
  attrs?: Record<string, Record<string, Record<string, JsonValue>>> | null
  /** 表头引用字段的属性（RecordData.attrs） */
  headerAttrs?: Record<string, Record<string, JsonValue>> | null
  /** 已翻译的错误文案，键为完整错误路径（lines[3].qty / lines[3] / lines） */
  errors: ReadonlyMap<string, string>
}>()
const rows = defineModel<Record<string, JsonValue>[]>({ required: true })
const emit = defineEmits<{
  /** 单元格编辑完成（失焦 / 选定），SfForm 据此校验该格 */
  cellChange: [index: number, column: FormFieldSchema]
  /** fill 的目标是表头字段 */
  fillHeader: [path: string, value: JsonValue]
  /** 增删、调序：行下标变了，按下标记的错误失效 */
  reshape: []
}>()

const { t, locale } = useI18n()

const locked = computed(() => props.readonly === true || props.detail.readonly === true)
const columns = computed(() => props.detail.fields.filter((column) => column.hidden !== true))
const title = computed(() =>
  props.detail.title ? props.detail.title : props.detail.titleKey ? t(props.detail.titleKey) : '',
)
const canAdd = computed(
  () => !locked.value && (props.detail.maxRows == null || rows.value.length < props.detail.maxRows),
)

/* 行的前端标识：已有 id 的行用 id，新行用临时编号；增删、调序时与行数组同步移动 */
let seq = 0
const newKey = () => `new-${++seq}`
const keys = ref<string[]>([])
watch(
  rows,
  (list) => {
    keys.value = alignKeys(list, keys.value, newKey)
  },
  { immediate: true },
)

/** 本次编辑中选定的引用（显示文本与属性），优先于记录回显的 display / attrs */
const picked = ref(new Map<string, { label: string; attrs: Record<string, JsonValue> }>())
/** 用户手动改过的单元格：fill 不覆盖（契约 §3.5） */
const touched = new Set<string>()
const cellId = (key: string, column: string) => `${key}|${column}`

function labelOf(index: number, column: FormFieldSchema): string | null {
  const key = keys.value[index]!
  const local = picked.value.get(cellId(key, column.key))
  if (local) {
    return local.label
  }
  const shown = props.display?.[key]?.[column.key]
  return typeof shown === 'string' ? shown : null
}

function attrsOf(path: string, index: number): Record<string, JsonValue> | null {
  if (path.startsWith('row.')) {
    const column = path.slice(4)
    const key = keys.value[index]!
    // 引用已清空：不再沿用记录原有的单位属性
    if (isEmptyValue(getFieldValue(current[index]!, column))) {
      return null
    }
    return picked.value.get(cellId(key, column))?.attrs ?? props.attrs?.[key]?.[column] ?? null
  }
  return props.headerAttrs?.[path] ?? null
}

function ruleFor(column: FormFieldSchema, index: number) {
  const from = column.quantity?.unitFrom
  return quantityRule(column, from ? attrsOf(from, index) : null)
}

/**
 * 最新的行：同一事件里控件会连发 update 与 change / pick，父组件回传新值之前 v-model 仍是旧值，
 * 所有修改都基于这份同步维护的快照，避免后一个事件用旧行覆盖前一个
 */
let current = rows.value
watch(rows, (list) => (current = list))

function commit(next: Record<string, JsonValue>[]) {
  current = next
  rows.value = next
}

/** 手动输入：记入 touched，清除该格错误由 SfForm 处理 */
function updateCell(index: number, column: FormFieldSchema, value: JsonValue) {
  const next = cloneJson(current) as Record<string, JsonValue>[]
  setFieldValue(next[index]!, column.key, value)
  touched.add(cellId(keys.value[index]!, column.key))
  commit(next)
}

/** 值提交编辑（失焦 / 回车）：数量列先按单位舍入写回，再通知校验 */
function changeCell(index: number, column: FormFieldSchema) {
  const rule = ruleFor(column, index)
  if (rule) {
    const before = getFieldValue(current[index]!, column.key)
    const rounded = roundByRule(before, rule)
    if (rounded !== undefined && rounded !== before) {
      const next = cloneJson(current) as Record<string, JsonValue>[]
      setFieldValue(next[index]!, column.key, rounded)
      commit(next)
    }
  }
  emit('cellChange', index, column)
}

/** 选定引用：写值、记显示文本与属性、fill 带出、依赖该单位的数量列重新舍入 */
function pickCell(index: number, column: FormFieldSchema, item: LookupItem | null) {
  const key = keys.value[index]!
  const next = cloneJson(current) as Record<string, JsonValue>[]
  const row = next[index]!
  setFieldValue(row, column.key, item?.id ?? null)
  touched.add(cellId(key, column.key))
  const map = new Map(picked.value)
  if (item) {
    map.set(cellId(key, column.key), { label: item.label, attrs: item.attrs ?? {} })
  } else {
    map.delete(cellId(key, column.key))
  }
  picked.value = map

  const fills = applyPick(
    props.detail,
    row,
    column,
    item?.attrs ?? null,
    props.headerValues,
    (path) => touched.has(cellId(key, path)),
  )
  fills.forEach(([path, value]) => emit('fillHeader', path, value))
  commit(next)
  emit('cellChange', index, column)
}

function addRow() {
  keys.value = [...keys.value, newKey()]
  emit('reshape')
  commit([...cloneJson(current), createDetailRow(props.detail)])
}

function removeRow(index: number) {
  keys.value = keys.value.filter((_, i) => i !== index)
  emit('reshape')
  commit(cloneJson(current).filter((_, i) => i !== index))
}

function moveRow(index: number, offset: -1 | 1) {
  const target = index + offset
  const next = cloneJson(current) as Record<string, JsonValue>[]
  const order = [...keys.value]
  if (target < 0 || target >= next.length) {
    return
  }
  ;[next[index], next[target]] = [next[target]!, next[index]!]
  ;[order[index], order[target]] = [order[target]!, order[index]!]
  keys.value = order
  emit('reshape')
  commit(next)
}

const cellEditable = (column: FormFieldSchema) =>
  !locked.value &&
  column.readonly !== true &&
  (isEditableType(column.type) || column.type === 'reference')

function shownText(column: FormFieldSchema, index: number) {
  const row = rows.value[index]!
  const label = column.type === 'reference' ? labelOf(index, column) : null
  const names = props.display?.[keys.value[index]!]?.[column.key]
  const text = formatFieldValue(column, getFieldValue(row, column.key), {
    t,
    locale: locale.value,
    display: label ? { [column.key]: label } : names ? { [column.key]: names } : null,
  })
  return Array.isArray(text) ? text.join('、') : text
}

const isRequired = (column: FormFieldSchema) =>
  !locked.value && column.readonly !== true && column.required === true
const cellError = (index: number, column: FormFieldSchema) =>
  props.errors.get(`${props.detail.key}[${index}].${column.key}`) ?? ''
const tableErrors = computed(() => {
  const list: string[] = []
  const own = props.errors.get(props.detail.key)
  if (own) {
    list.push(own)
  }
  rows.value.forEach((_, index) => {
    const text = props.errors.get(`${props.detail.key}[${index}]`)
    if (text) {
      list.push(`${index + 1}: ${text}`)
    }
  })
  return list
})
</script>

<template>
  <section class="sf-detail" :data-detail="detail.key">
    <header class="sf-detail__head">
      <h3 v-if="title" class="sf-detail__title">{{ title }}</h3>
      <el-button
        v-if="!locked"
        size="small"
        :disabled="!canAdd"
        data-action="add-row"
        @click="addRow"
      >
        {{ t('ui.kernel.schema_form.detail.add_row') }}
      </el-button>
    </header>
    <el-table
      :data="rows"
      border
      size="small"
      :empty-text="t('ui.kernel.schema_form.detail.empty')"
    >
      <el-table-column
        v-for="column in columns"
        :key="column.key"
        :min-width="column.width ?? 140"
        :width="column.width ?? undefined"
      >
        <template #header>
          <span :class="{ 'sf-detail__required': isRequired(column) }">{{
            fieldLabel(t, column)
          }}</span>
        </template>
        <template #default="{ row: item, $index: index }">
          <div class="sf-detail__cell" :data-cell="`${index}.${column.key}`">
            <SfReferenceSelect
              v-if="column.type === 'reference' && cellEditable(column)"
              :field="column"
              :model-value="(getFieldValue(item, column.key) as string | null | undefined) ?? null"
              :label="labelOf(index, column)"
              :extra="resolveExtra(column, item, headerValues)"
              @pick="(picked) => pickCell(index, column, picked)"
            />
            <SfFieldControl
              v-else-if="cellEditable(column)"
              :field="column"
              :model-value="getFieldValue(item, column.key)"
              @update:model-value="(value) => updateCell(index, column, value)"
              @change="changeCell(index, column)"
            />
            <span v-else class="sf-detail__text">{{ shownText(column, index) }}</span>
            <div v-if="cellError(index, column)" class="sf-detail__error">
              {{ cellError(index, column) }}
            </div>
          </div>
        </template>
      </el-table-column>
      <el-table-column v-if="!locked" :width="150" fixed="right">
        <template #default="{ $index: index }">
          <el-button link size="small" :disabled="index === 0" @click="moveRow(index, -1)">
            {{ t('ui.kernel.schema_form.detail.move_up') }}
          </el-button>
          <el-button
            link
            size="small"
            :disabled="index === rows.length - 1"
            @click="moveRow(index, 1)"
          >
            {{ t('ui.kernel.schema_form.detail.move_down') }}
          </el-button>
          <el-button
            link
            size="small"
            type="danger"
            data-action="remove-row"
            @click="removeRow(index)"
          >
            {{ t('common.action.delete') }}
          </el-button>
        </template>
      </el-table-column>
    </el-table>
    <div v-for="text in tableErrors" :key="text" class="sf-detail__error" data-table-error>
      {{ text }}
    </div>
  </section>
</template>

<style scoped>
.sf-detail__head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: var(--el-component-size-small);
}

.sf-detail__title {
  margin: 0;
  font-size: var(--el-font-size-medium);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.sf-detail__required::before {
  margin-right: 4px;
  color: var(--el-color-danger);
  content: '*';
}

.sf-detail__error {
  font-size: var(--el-font-size-extra-small);
  line-height: 1.5;
  color: var(--el-color-danger);
}

.sf-detail__text {
  word-break: break-all;
}
</style>
