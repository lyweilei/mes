<script setup lang="ts">
import {
  isListOperator,
  isValuelessOperator,
  type FilterOperator,
  type JsonValue,
  type ListFieldSchema,
} from '@mes/shared'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import SfFilterInput from './SfFilterInput.vue'

/** 按运算符给出值的输入（契约 §7.2）：为空类不需要值；范围为两端（任一端可不填）；集合为多选 */
const props = defineProps<{
  field: ListFieldSchema
  operator: FilterOperator
  modelValue: JsonValue | undefined
}>()
const emit = defineEmits<{ 'update:modelValue': [value: JsonValue] }>()

const { t } = useI18n()

const range = computed<[JsonValue, JsonValue]>(() => {
  const [from = null, to = null] = Array.isArray(props.modelValue) ? props.modelValue : []
  return [from, to]
})

function updateEnd(index: 0 | 1, value: JsonValue) {
  const next: [JsonValue, JsonValue] = [...range.value]
  next[index] = value
  emit('update:modelValue', next)
}
</script>

<template>
  <div v-if="isValuelessOperator(operator)" class="sf-filter-value" />
  <div v-else-if="operator === 'between'" class="sf-filter-value sf-filter-value--range">
    <SfFilterInput
      :field="field"
      :model-value="range[0]"
      :placeholder="t('ui.kernel.schema_table.filter.range_from')"
      @update:model-value="(value) => updateEnd(0, value)"
    />
    <span class="sf-filter-value__separator">-</span>
    <SfFilterInput
      :field="field"
      :model-value="range[1]"
      :placeholder="t('ui.kernel.schema_table.filter.range_to')"
      @update:model-value="(value) => updateEnd(1, value)"
    />
  </div>
  <SfFilterInput
    v-else
    :field="field"
    :model-value="modelValue"
    :multiple="isListOperator(operator)"
    class="sf-filter-value"
    @update:model-value="(value) => emit('update:modelValue', value)"
  />
</template>

<style scoped>
.sf-filter-value--range {
  display: flex;
  gap: var(--el-component-size-small);
  align-items: center;
}

.sf-filter-value__separator {
  color: var(--el-text-color-secondary);
}
</style>
