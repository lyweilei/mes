<script setup lang="ts">
import type { FieldDefinitionDto } from '@mes/api-client'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import { defaultKind, type DefaultValue } from './form-draft'

/**
 * 表单设计里「新建时的默认值」输入：按字段类型给对应控件（ADR 0043 #4）。
 * 引用、附件、计算字段、日期时间不能设默认值，显示占位。空值一律为 `null`（即没有默认值）。
 */
const props = defineProps<{ field: FieldDefinitionDto; disabled?: boolean }>()
const model = defineModel<DefaultValue | null>({ required: true })

const { t } = useI18n()
const kind = computed(() => defaultKind(props.field.type))
const options = computed(() =>
  (props.field.options ?? [])
    .filter((option) => !option.disabled)
    .map((option) => ({ value: option.value, label: option.label ?? option.value })),
)

const text = computed({
  get: () => (typeof model.value === 'string' ? model.value : ''),
  set: (value: string) => (model.value = value.trim() === '' ? null : value),
})
const integer = computed({
  get: () => (typeof model.value === 'number' ? model.value : null),
  set: (value: number | null | undefined) => (model.value = value ?? null),
})
const multiple = computed({
  get: () => (Array.isArray(model.value) ? model.value : []),
  set: (value: string[]) => (model.value = value.length > 0 ? value : null),
})
/** 开关：未设置 / 是 / 否 三态 */
const flag = computed({
  get: () => (typeof model.value === 'boolean' ? (model.value ? 'yes' : 'no') : ''),
  set: (value: string) => (model.value = value === '' ? null : value === 'yes'),
})
const single = computed({
  get: () => (typeof model.value === 'string' ? model.value : ''),
  set: (value: string | undefined) => (model.value = value ? value : null),
})
</script>

<template>
  <el-input v-if="kind === 'text' || kind === 'decimal'" v-model="text" :disabled="disabled" />
  <el-input-number
    v-else-if="kind === 'integer'"
    v-model="integer"
    :disabled="disabled"
    :controls="false"
    :value-on-clear="null"
  />
  <el-date-picker
    v-else-if="kind === 'date'"
    v-model="single"
    type="date"
    value-format="YYYY-MM-DD"
    :disabled="disabled"
  />
  <el-select v-else-if="kind === 'select'" v-model="single" clearable :disabled="disabled">
    <el-option v-for="item in options" :key="item.value" :value="item.value" :label="item.label" />
  </el-select>
  <el-select
    v-else-if="kind === 'multiSelect'"
    v-model="multiple"
    multiple
    clearable
    :disabled="disabled"
  >
    <el-option v-for="item in options" :key="item.value" :value="item.value" :label="item.label" />
  </el-select>
  <el-select v-else-if="kind === 'switch'" v-model="flag" clearable :disabled="disabled">
    <el-option value="yes" :label="t('common.value.yes')" />
    <el-option value="no" :label="t('common.value.no')" />
  </el-select>
  <span v-else class="default-value__none">{{
    t('ui.kernel.form_design.default_unsupported')
  }}</span>
</template>

<style scoped>
.default-value__none {
  color: var(--el-text-color-placeholder);
}
</style>
