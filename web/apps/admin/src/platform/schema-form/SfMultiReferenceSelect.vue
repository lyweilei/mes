<script setup lang="ts">
import type { FormFieldSchema } from '@mes/shared'
import { computed, inject, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { REFERENCE_LOOKUP, type LookupItem } from '@/platform/schema-table/types'

/**
 * 多值引用字段（`multiReference`）的候选选择：远程搜索，候选来自 `reference.lookupUrl`，值为 UUID 数组。
 * `labels` 是记录数据 `display` 里与当前值一一对应的显示名（缺省时显示 ID）。
 */
const props = defineProps<{
  field: FormFieldSchema
  modelValue: string[]
  labels?: string[]
}>()
const emit = defineEmits<{ 'update:modelValue': [value: string[]]; change: [] }>()

const { t } = useI18n()
const lookup = inject(REFERENCE_LOOKUP, undefined)
const PAGE_SIZE = 20

const loading = ref(false)
const found = ref<LookupItem[]>([])
/** 已知的 ID → 名称：用户选过的候选项在搜索结果变化后仍显示名称 */
const known = ref(new Map<string, string>())
let requestNo = 0

async function search(keyword: string) {
  const reference = props.field.reference
  const no = ++requestNo
  if (!lookup || !reference) {
    found.value = []
    return
  }
  loading.value = true
  try {
    const result = await lookup(reference.lookupUrl, { keyword, page: 1, pageSize: PAGE_SIZE })
    if (no === requestNo) {
      found.value = result.items
      const next = new Map(known.value)
      for (const item of result.items) {
        next.set(item.id, item.label)
      }
      known.value = next
    }
  } finally {
    if (no === requestNo) {
      loading.value = false
    }
  }
}

const options = computed(() => {
  const list = found.value.map((item) => ({ value: item.id, label: item.label }))
  props.modelValue.forEach((id, index) => {
    if (!list.some((item) => item.value === id)) {
      list.push({ value: id, label: known.value.get(id) ?? props.labels?.[index] ?? id })
    }
  })
  return list
})

function onChange(value: string[]) {
  emit('update:modelValue', value)
  emit('change')
}
</script>

<template>
  <el-select
    :model-value="modelValue"
    multiple
    filterable
    remote
    clearable
    :remote-method="search"
    :loading="loading"
    :placeholder="t('common.placeholder.select')"
    @visible-change="(visible: boolean) => visible && search('')"
    @update:model-value="onChange"
  >
    <el-option
      v-for="option in options"
      :key="option.value"
      :value="option.value"
      :label="option.label"
    />
  </el-select>
</template>
