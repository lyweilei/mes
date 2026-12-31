<script setup lang="ts">
import type { FormFieldSchema, JsonValue } from '@mes/shared'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import { optionLabel } from './field-text'
import { inputToValue, valueToInput } from './input-value'

/** 可编辑字段的输入控件（契约 §3.1 的文本、数值、日期、单选、多选、开关） */
const props = defineProps<{ field: FormFieldSchema; modelValue: JsonValue | undefined }>()
const emit = defineEmits<{ 'update:modelValue': [value: JsonValue]; change: [] }>()

const { t } = useI18n()

/** 日期时间按 ISO 8601 带偏移提交（契约 §3.1） */
const DATETIME_FORMAT = 'YYYY-MM-DDTHH:mm:ssZ'

const update = (value: JsonValue) => emit('update:modelValue', value)

const text = computed({
  get: () => valueToInput(props.modelValue),
  set: (input: string) => update(inputToValue(props.field.type, input)),
})

const choice = computed({
  get: () => (typeof props.modelValue === 'string' ? props.modelValue : null),
  set: (value: string | null | undefined) => update(value ?? null),
})

const choices = computed({
  get: () => (Array.isArray(props.modelValue) ? (props.modelValue as string[]) : []),
  set: (value: string[]) => update(value),
})

const checked = computed({
  get: () => props.modelValue === true,
  set: (value: boolean | string | number) => update(value === true),
})

/** 停用的选项只用于显示已有数据，不可新选（契约 §3.4） */
const options = computed(() =>
  (props.field.options ?? []).map((option) => ({
    value: option.value,
    label: optionLabel(t, option),
    disabled: option.disabled === true,
  })),
)
</script>

<template>
  <div class="sf-control">
    <el-input
      v-if="
        field.type === 'text' ||
        field.type === 'integer' ||
        field.type === 'decimal' ||
        field.type === 'money'
      "
      v-model="text"
      :inputmode="field.type === 'text' ? undefined : 'decimal'"
      :placeholder="t('common.placeholder.input')"
      clearable
      @change="emit('change')"
    />
    <el-input
      v-else-if="field.type === 'textarea'"
      v-model="text"
      type="textarea"
      :autosize="{ minRows: 2, maxRows: 6 }"
      :placeholder="t('common.placeholder.input')"
      @change="emit('change')"
    />
    <el-date-picker
      v-else-if="field.type === 'date' || field.type === 'datetime'"
      v-model="choice"
      :type="field.type"
      :value-format="field.type === 'date' ? 'YYYY-MM-DD' : DATETIME_FORMAT"
      :placeholder="t('common.placeholder.select')"
      @change="emit('change')"
    />
    <el-select
      v-else-if="field.type === 'select'"
      v-model="choice"
      :placeholder="t('common.placeholder.select')"
      :value-on-clear="null"
      clearable
      @change="emit('change')"
    >
      <el-option
        v-for="option in options"
        :key="option.value"
        :value="option.value"
        :label="option.label"
        :disabled="option.disabled"
      />
    </el-select>
    <el-select
      v-else-if="field.type === 'multiSelect'"
      v-model="choices"
      :placeholder="t('common.placeholder.select')"
      multiple
      clearable
      @change="emit('change')"
    >
      <el-option
        v-for="option in options"
        :key="option.value"
        :value="option.value"
        :label="option.label"
        :disabled="option.disabled"
      />
    </el-select>
    <el-switch v-else-if="field.type === 'switch'" v-model="checked" @change="emit('change')" />
  </div>
</template>

<style scoped>
@reference '../../app/styles/index.css';

/* 日期选择器默认定宽，与其他控件一样占满栅格 */
.sf-control :deep(.el-date-editor) {
  @apply tw:w-full;
}
</style>
