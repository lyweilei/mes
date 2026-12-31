<script setup lang="ts">
import { effectiveType, type JsonValue, type ListFieldSchema } from '@mes/shared'
import { computed, inject, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { optionLabel } from '@/platform/schema-form/field-text'
import { inputToValue, valueToInput } from '@/platform/schema-form/input-value'

import { REFERENCE_LOOKUP } from './types'

/**
 * 筛选条件中的一个值（契约 §7.2「单值」），`multiple` 时为一组值（in / notIn）。
 * 停用的选项也可以选：用于筛选已有数据。
 */
const props = defineProps<{
  field: ListFieldSchema
  modelValue: JsonValue | undefined
  multiple?: boolean
  placeholder?: string
}>()
const emit = defineEmits<{ 'update:modelValue': [value: JsonValue] }>()

const { t } = useI18n()
const lookup = inject(REFERENCE_LOOKUP, undefined)

/** 日期时间按 ISO 8601 带偏移提交（契约 §3.1） */
const DATETIME_FORMAT = 'YYYY-MM-DDTHH:mm:ssZ'
const LOOKUP_PAGE_SIZE = 20

const type = computed(() => effectiveType(props.field))
const kind = computed(() => {
  switch (type.value) {
    case 'select':
    case 'multiSelect':
    case 'switch':
      return 'options'
    case 'reference':
    case 'multiReference':
      return 'reference'
    case 'date':
    case 'datetime':
      return 'date'
    default:
      return props.multiple ? 'tags' : 'text'
  }
})

const update = (value: JsonValue) => emit('update:modelValue', value)

const text = computed({
  get: () => valueToInput(props.modelValue),
  set: (input: string) => update(inputToValue(type.value, input)),
})

const date = computed({
  get: () => (typeof props.modelValue === 'string' ? props.modelValue : null),
  set: (value: string | null | undefined) => update(value ?? null),
})

const choice = computed({
  get: () => props.modelValue ?? (props.multiple ? [] : null),
  set: (value: JsonValue | undefined) => update(value ?? (props.multiple ? [] : null)),
})

/** 引用的显示名缓存：已选的值在候选结果变化后仍显示名称 */
const known = ref(new Map<string, string>())
const loading = ref(false)
const found = ref<string[]>([])

async function search(keyword: string) {
  if (!lookup || !props.field.reference) {
    return
  }
  loading.value = true
  try {
    const result = await lookup(props.field.reference.lookupUrl, {
      keyword,
      page: 1,
      pageSize: LOOKUP_PAGE_SIZE,
    })
    const next = new Map(known.value)
    result.items.forEach((item) => next.set(item.id, item.label))
    known.value = next
    found.value = result.items.map((item) => item.id)
  } finally {
    loading.value = false
  }
}

const selectedIds = computed(() => {
  const value = props.modelValue
  const list = Array.isArray(value) ? value : value == null ? [] : [value]
  return list.filter((item): item is string => typeof item === 'string')
})

const options = computed(() => {
  if (kind.value === 'reference') {
    const ids = [...new Set([...selectedIds.value, ...found.value])]
    return ids.map((id) => ({ value: id, label: known.value.get(id) ?? id }))
  }
  if (type.value === 'switch') {
    return [
      { value: true, label: t('common.value.yes') },
      { value: false, label: t('common.value.no') },
    ]
  }
  return (props.field.options ?? []).map((option) => ({
    value: option.value,
    label: optionLabel(t, option),
  }))
})

const shownPlaceholder = computed(
  () =>
    props.placeholder ??
    t(
      kind.value === 'text' || kind.value === 'tags'
        ? 'common.placeholder.input'
        : 'common.placeholder.select',
    ),
)

function onVisible(visible: boolean) {
  if (visible && found.value.length === 0) {
    void search('')
  }
}
</script>

<template>
  <el-input
    v-if="kind === 'text'"
    v-model="text"
    :inputmode="
      type === 'integer' || type === 'decimal' || type === 'money' ? 'decimal' : undefined
    "
    :placeholder="shownPlaceholder"
    clearable
    class="sf-filter-input"
  />
  <el-date-picker
    v-else-if="kind === 'date'"
    v-model="date"
    :type="type === 'datetime' ? 'datetime' : 'date'"
    :value-format="type === 'datetime' ? DATETIME_FORMAT : 'YYYY-MM-DD'"
    :placeholder="shownPlaceholder"
    class="sf-filter-input"
  />
  <el-select
    v-else
    v-model="choice"
    :multiple="multiple"
    :filterable="kind !== 'options' || multiple"
    :allow-create="kind === 'tags'"
    :default-first-option="kind === 'tags'"
    :remote="kind === 'reference'"
    :remote-method="search"
    :loading="loading"
    :value-on-clear="null"
    :placeholder="shownPlaceholder"
    collapse-tags
    collapse-tags-tooltip
    clearable
    class="sf-filter-input"
    @visible-change="(visible: boolean) => kind === 'reference' && onVisible(visible)"
  >
    <el-option
      v-for="option in options"
      :key="String(option.value)"
      :value="option.value"
      :label="option.label"
    />
  </el-select>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.sf-filter-input,
.sf-filter-input:deep(.el-date-editor) {
  @apply tw:w-full;
}
</style>
