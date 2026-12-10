<script setup lang="ts">
import {
  createFilterDraft,
  emptyFilterValue,
  filterOperatorsOf,
  isListOperator,
  isValuelessOperator,
  type FilterDraft,
  type FilterOperator,
  type JsonValue,
  type ListFieldSchema,
  type ListSchema,
} from '@mes/shared'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import { fieldLabel } from '@/platform/schema-form/field-text'

import SfFilterValue from './SfFilterValue.vue'
import { operatorLabelKey } from './table-columns'

/**
 * 筛选面板（契约 §7.1、§7.2）：每行一个条件「字段 + 运算符 + 值」，条件之间为「且」。
 * 可选的字段是 Schema 中 filterable 的字段（含自定义字段），运算符取字段下发的 operators。
 */
const props = defineProps<{
  schema: ListSchema
  /** 与条件一一对应的已翻译错误文案；空字符串表示无错误 */
  errors?: readonly string[]
}>()
const drafts = defineModel<FilterDraft[]>({ required: true })
const emit = defineEmits<{ search: []; reset: [] }>()

const { t } = useI18n()

const filterable = computed(() =>
  props.schema.fields.filter((field) => filterOperatorsOf(field).length > 0),
)
const fieldMap = computed(() => new Map(filterable.value.map((field) => [field.key, field])))

const rows = computed(() =>
  drafts.value.flatMap((draft, index) => {
    const field = fieldMap.value.get(draft.field)
    return field ? [{ index, draft, field, operators: filterOperatorsOf(field) }] : []
  }),
)

function replace(index: number, draft: FilterDraft) {
  drafts.value = drafts.value.map((item, at) => (at === index ? draft : item))
}

function add() {
  const [first] = filterable.value
  if (first) {
    drafts.value = [...drafts.value, createFilterDraft(first)]
  }
}

function remove(index: number) {
  drafts.value = drafts.value.filter((_, at) => at !== index)
}

function changeField(index: number, key: string) {
  const field = fieldMap.value.get(key) as ListFieldSchema
  replace(index, createFilterDraft(field))
}

/** 值的形状：运算符切换后形状相同则保留已填的值 */
const shape = (operator: FilterOperator) =>
  isValuelessOperator(operator)
    ? 'none'
    : isListOperator(operator)
      ? 'list'
      : operator === 'between'
        ? 'range'
        : 'single'

function changeOperator(index: number, operator: FilterOperator) {
  const draft = drafts.value[index] as FilterDraft
  const value = shape(operator) === shape(draft.operator) ? draft.value : emptyFilterValue(operator)
  replace(index, { ...draft, operator, value })
}

function changeValue(index: number, value: JsonValue) {
  replace(index, { ...(drafts.value[index] as FilterDraft), value })
}
</script>

<template>
  <div class="sf-filter-panel">
    <div v-for="row in rows" :key="row.index" class="sf-filter-panel__row" :data-filter="row.index">
      <el-select
        :model-value="row.draft.field"
        filterable
        class="sf-filter-panel__field"
        @update:model-value="(key: string) => changeField(row.index, key)"
      >
        <el-option
          v-for="field in filterable"
          :key="field.key"
          :value="field.key"
          :label="fieldLabel(t, field)"
        />
      </el-select>
      <el-select
        :model-value="row.draft.operator"
        class="sf-filter-panel__operator"
        @update:model-value="(operator: FilterOperator) => changeOperator(row.index, operator)"
      >
        <el-option
          v-for="operator in row.operators"
          :key="operator"
          :value="operator"
          :label="t(operatorLabelKey(operator))"
        />
      </el-select>
      <div class="sf-filter-panel__value">
        <SfFilterValue
          :field="row.field"
          :operator="row.draft.operator"
          :model-value="row.draft.value"
          @update:model-value="(value) => changeValue(row.index, value)"
        />
        <div v-if="errors?.[row.index]" class="sf-filter-panel__error">
          {{ errors[row.index] }}
        </div>
      </div>
      <el-button link type="danger" class="sf-filter-panel__remove" @click="remove(row.index)">
        {{ t('common.action.delete') }}
      </el-button>
    </div>
    <div class="sf-filter-panel__actions">
      <el-button v-if="filterable.length > 0" class="sf-filter-panel__add" @click="add">
        {{ t('ui.kernel.schema_table.filter.add') }}
      </el-button>
      <el-button type="primary" class="sf-filter-panel__search" @click="emit('search')">
        {{ t('common.action.search') }}
      </el-button>
      <el-button class="sf-filter-panel__reset" @click="emit('reset')">
        {{ t('common.action.reset') }}
      </el-button>
    </div>
  </div>
</template>

<style scoped>
.sf-filter-panel__row {
  display: grid;
  grid-template-columns: 180px 120px minmax(240px, 480px) max-content;
  justify-content: start;
  gap: var(--el-component-size-small);
  align-items: start;
  margin-bottom: var(--el-component-size-small);
}

.sf-filter-panel__error {
  font-size: var(--el-font-size-extra-small);
  line-height: 1.5;
  color: var(--el-color-danger);
}

.sf-filter-panel__remove {
  height: var(--el-component-size);
}
</style>
