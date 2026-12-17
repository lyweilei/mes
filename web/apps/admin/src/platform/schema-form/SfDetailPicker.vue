<script setup lang="ts">
import {
  pickedTargets,
  pickerAccess,
  rebuildPickerRows,
  type FormDetail,
  type JsonValue,
} from '@mes/shared'
import { computed, inject, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { REFERENCE_LOOKUP, type LookupItem } from '@/platform/schema-table/types'

/**
 * 选择器子表（契约 §4.4，1.2）：多选引用。数据仍是子表行，选中即行、取消即删行；
 * 取消再选沿用原行 id。候选只含启用项，已选但后来被停用的项仍保留并标注（detailAttrs 的 isEnabled）。
 */
const props = defineProps<{
  detail: FormDetail
  /** 整张表单只读（mode = view） */
  readonly?: boolean
  /** 行 id → 列键 → 引用显示文本（detailDisplay[子表键]） */
  display?: Record<string, Record<string, string | string[]>> | null
  /** 行 id → 列键 → 引用记录属性（detailAttrs[子表键]） */
  attrs?: Record<string, Record<string, Record<string, JsonValue>>> | null
  /** 已翻译的错误文案，键为完整错误路径 */
  errors: ReadonlyMap<string, string>
}>()
const rows = defineModel<Record<string, JsonValue>[]>({ required: true })

const { t } = useI18n()
const lookup = inject(REFERENCE_LOOKUP, undefined)
const PAGE_SIZE = 20

const column = computed(() => props.detail.fields.find((f) => f.key === props.detail.pickerColumn)!)
const access = computed(() => pickerAccess(props.detail, props.readonly))
const title = computed(() =>
  props.detail.title ? props.detail.title : props.detail.titleKey ? t(props.detail.titleKey) : '',
)
const selected = computed(() => pickedTargets(rows.value, column.value.key))
/** 子表级、整行与单元格错误（`key` / `key[0]` / `key[0].col`）都显示在选择器下 */
const error = computed(() => {
  const key = props.detail.key
  const messages = [...props.errors]
    .filter(([path]) => path === key || path.startsWith(`${key}[`))
    .map(([, message]) => message)
  return messages.length > 0 ? [...new Set(messages)].join('；') : undefined
})

/** 本次编辑中见过的候选文本：取消再选、翻页后仍能显示标签 */
const known = ref(new Map<string, string>())
const found = ref<LookupItem[]>([])
const loading = ref(false)
let requestNo = 0

/** 记录回显：目标 ID → 文本 / 是否已停用 */
const echo = computed(() => {
  const labels = new Map<string, string>()
  const disabled = new Set<string>()
  for (const row of rows.value) {
    const target = row[column.value.key]
    const id = row.id
    if (typeof target !== 'string' || typeof id !== 'string') {
      continue
    }
    const text = props.display?.[id]?.[column.value.key]
    if (typeof text === 'string') {
      labels.set(target, text)
    }
    if (props.attrs?.[id]?.[column.value.key]?.isEnabled === false) {
      disabled.add(target)
    }
  }
  return { labels, disabled }
})
watch(
  () => echo.value.labels,
  (labels) => {
    for (const [id, label] of labels) {
      known.value.set(id, label)
    }
  },
  { immediate: true },
)

async function search(keyword: string): Promise<void> {
  const reference = column.value.reference
  if (!lookup || !reference) {
    found.value = []
    return
  }
  const no = ++requestNo
  loading.value = true
  try {
    const result = await lookup(reference.lookupUrl, { keyword, page: 1, pageSize: PAGE_SIZE })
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
  for (const id of selected.value) {
    if (!list.some((item) => item.value === id)) {
      list.unshift({ value: id, label: known.value.get(id) ?? id })
    }
  }
  return list.map((item) => ({
    ...item,
    label: echo.value.disabled.has(item.value)
      ? t('ui.kernel.schema_form.picker_disabled', { label: item.label })
      : item.label,
  }))
})

/** 本次编辑中见过的已有行（目标 → 行）：取消再选时复用原行 id，保存时不会变成删旧建新 */
const seenRows = new Map<string, Record<string, JsonValue>>()
watch(
  rows,
  (list) => {
    for (const row of list) {
      const target = row[column.value.key]
      if (typeof target === 'string' && typeof row.id === 'string') {
        seenRows.set(target, row)
      }
    }
  },
  { immediate: true },
)

function update(targets: string[]): void {
  rows.value = rebuildPickerRows(targets, [...seenRows.values()], column.value.key)
}
</script>

<template>
  <el-form-item v-if="access.visible" class="sf-picker" :label="title" :error="error">
    <el-select
      :model-value="selected"
      multiple
      filterable
      remote
      collapse-tags-tooltip
      :disabled="access.locked"
      :remote-method="search"
      :loading="loading"
      :placeholder="t('common.placeholder.select')"
      @visible-change="(visible: boolean) => visible && search('')"
      @update:model-value="update"
    >
      <el-option
        v-for="option in options"
        :key="option.value"
        :value="option.value"
        :label="option.label"
      />
    </el-select>
  </el-form-item>
</template>
