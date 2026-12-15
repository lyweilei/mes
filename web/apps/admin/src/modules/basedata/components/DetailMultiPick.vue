<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import type { PickLookup } from '../pages/process-api'

/**
 * 多选引用（工序的「报工用户」「不良品项」）：契约暂不支持多选引用，所以由页面把单列子表渲染成多选再转成行（ADR 0062 #2）。
 * 候选只含启用项；已选中后来被停用的项仍保留并标注，由 `disabledIds` 给出。
 */
const props = defineProps<{
  lookup: PickLookup
  /** 已选目标 ID */
  modelValue: string[]
  /** 已选目标的显示文本（记录回显），ID → 文本 */
  labels?: Record<string, string>
  /** 已选但已停用的目标 ID */
  disabledIds?: ReadonlySet<string>
  placeholder?: string
  /** 只读：显示已选项，不可修改 */
  disabled?: boolean
}>()
const emit = defineEmits<{ 'update:modelValue': [value: string[]] }>()

const { t } = useI18n()
const loading = ref(false)
const found = ref<{ id: string; label: string }[]>([])
/** 本次编辑中见过的候选文本：取消再选、翻页后仍能显示标签 */
const known = ref(new Map<string, string>())
let requestNo = 0

watch(
  () => props.labels,
  (labels) => {
    for (const [id, label] of Object.entries(labels ?? {})) {
      known.value.set(id, label)
    }
  },
  { immediate: true, deep: true },
)

async function search(keyword: string): Promise<void> {
  const no = ++requestNo
  loading.value = true
  try {
    const result = await props.lookup(keyword)
    if (no === requestNo) {
      found.value = result.items
      for (const item of result.items) {
        known.value.set(item.id, item.label)
      }
    }
  } finally {
    if (no === requestNo) {
      loading.value = false
    }
  }
}

const options = computed(() => {
  const list = found.value.map((item) => ({ value: item.id, label: item.label }))
  for (const id of props.modelValue) {
    if (!list.some((item) => item.value === id)) {
      list.unshift({ value: id, label: known.value.get(id) ?? id })
    }
  }
  return list.map((item) => ({
    ...item,
    label: props.disabledIds?.has(item.value)
      ? t('ui.basedata.process.pick_disabled', { label: item.label })
      : item.label,
  }))
})
</script>

<template>
  <el-select
    :model-value="modelValue"
    multiple
    :disabled="disabled"
    filterable
    remote
    collapse-tags-tooltip
    :remote-method="search"
    :loading="loading"
    :placeholder="placeholder ?? t('common.placeholder.select')"
    @visible-change="(visible: boolean) => visible && search('')"
    @update:model-value="(value: string[]) => emit('update:modelValue', value)"
  >
    <el-option
      v-for="option in options"
      :key="option.value"
      :value="option.value"
      :label="option.label"
    />
  </el-select>
</template>
