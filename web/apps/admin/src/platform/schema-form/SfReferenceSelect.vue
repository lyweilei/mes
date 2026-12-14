<script setup lang="ts">
import type { FormFieldSchema } from '@mes/shared'
import { computed, inject, ref } from 'vue'

import { REFERENCE_LOOKUP, type LookupItem } from '@/platform/schema-table/types'

import { useI18n } from 'vue-i18n'

/**
 * 引用字段的候选选择（契约 §3.4 / §3.5）：远程搜索，候选来自 `reference.lookupUrl`。
 * `extra` 是 `reference.params` 解析出的附加查询参数；为 null 表示某个依赖为空，不发请求、候选项为空。
 */
const props = defineProps<{
  field: FormFieldSchema
  modelValue: string | null
  /** 当前值的显示文本（记录数据的 display，或刚选定的候选项） */
  label?: string | null
  extra?: Record<string, string | string[]> | null
}>()
const emit = defineEmits<{
  'update:modelValue': [value: string | null]
  pick: [item: LookupItem | null]
  change: []
}>()

const { t } = useI18n()
const lookup = inject(REFERENCE_LOOKUP, undefined)
const PAGE_SIZE = 20

const loading = ref(false)
const found = ref<LookupItem[]>([])
/** 防止慢请求的结果覆盖较新的搜索 */
let requestNo = 0

async function search(keyword: string) {
  const reference = props.field.reference
  const no = ++requestNo
  if (!lookup || !reference || props.extra === null) {
    found.value = []
    return
  }
  loading.value = true
  try {
    const result = await lookup(reference.lookupUrl, {
      keyword,
      page: 1,
      pageSize: PAGE_SIZE,
      ...(props.extra ? { extra: props.extra } : {}),
    })
    if (no === requestNo) {
      found.value = result.items
    }
  } finally {
    if (no === requestNo) {
      loading.value = false
    }
  }
}

const options = computed(() => {
  const list = found.value.map((item) => ({ value: item.id, label: item.label }))
  const current = props.modelValue
  if (current && !list.some((item) => item.value === current)) {
    list.unshift({ value: current, label: props.label || current })
  }
  return list
})

function onChange(value: string | null | undefined) {
  const id = value ?? null
  emit('update:modelValue', id)
  emit(
    'pick',
    id === null ? null : (found.value.find((item) => item.id === id) ?? { id, label: id }),
  )
  emit('change')
}
</script>

<template>
  <el-select
    :model-value="modelValue"
    filterable
    remote
    clearable
    :remote-method="search"
    :loading="loading"
    :value-on-clear="null"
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
