<script setup lang="ts">
import { Close, Plus } from '@element-plus/icons-vue'
import type { ListFieldSchema, SortSpec } from '@mes/shared'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { fieldLabel } from '@/platform/schema-form/field-text'

const props = defineProps<{ fields: ListFieldSchema[] }>()
const sort = defineModel<SortSpec[]>({ required: true })
const { t } = useI18n()
const remaining = computed(() =>
  props.fields.find((field) => !sort.value.some((item) => item.field === field.key)),
)
function change(i: number, patch: Partial<SortSpec>) {
  sort.value = sort.value.map((item, index) => (i === index ? { ...item, ...patch } : item))
}
function add() {
  if (remaining.value && sort.value.length < 5)
    sort.value = [...sort.value, { field: remaining.value.key, direction: 'asc' }]
}
let source = -1
function move(index: number) {
  if (source < 0 || source === index) return
  const next = [...sort.value]
  const [item] = next.splice(source, 1)
  source = -1
  if (!item) return
  next.splice(index, 0, item)
  sort.value = next
}
</script>
<template>
  <div
    v-for="(item, i) in sort"
    :key="item.field"
    class="sort-line"
    :data-sort="item.field"
    draggable="true"
    @dragstart="source = i"
    @dragend="source = -1"
    @dragover.prevent
    @drop.prevent="move(i)"
  >
    <svg
      class="grip"
      width="12"
      height="16"
      viewBox="0 0 12 16"
      fill="currentColor"
      aria-hidden="true"
    >
      <g v-for="y in [2, 8, 14]" :key="y">
        <circle cx="3" :cy="y" r="1.5" />
        <circle cx="9" :cy="y" r="1.5" />
      </g>
    </svg>
    <el-select
      :model-value="item.field"
      filterable
      :teleported="false"
      @update:model-value="change(i, { field: $event })"
    >
      <el-option
        v-for="field in fields"
        :key="field.key"
        :label="fieldLabel(t, field)"
        :value="field.key"
        :disabled="sort.some((s, index) => index !== i && s.field === field.key)"
      />
    </el-select>
    <el-segmented
      :model-value="item.direction"
      :options="[
        { label: 'A ⟶ Z', value: 'asc' },
        { label: 'Z ⟶ A', value: 'desc' },
      ]"
      @update:model-value="change(i, { direction: $event })"
    />
    <el-button
      link
      :title="t('common.action.delete')"
      :icon="Close"
      @click="sort = sort.filter((_, idx) => idx !== i)"
    />
  </div>
  <el-button
    class="add-sort"
    link
    :icon="Plus"
    :disabled="!remaining || sort.length >= 5"
    @click="add"
    >{{ t('ui.kernel.schema_table.view.add_sort') }}</el-button
  >
</template>
<style scoped>
.sort-line {
  display: grid;
  grid-template-columns: 12px minmax(0, 1fr) min(48%, 196px) 18px;
  gap: var(--mes-space-3);
  align-items: center;
  margin-bottom: var(--mes-space-4);
}
.grip {
  cursor: grab;
  color: var(--el-text-color-secondary);
}
.sort-line .el-segmented {
  --el-segmented-item-selected-bg-color: var(--el-bg-color);
  --el-segmented-item-selected-color: var(--el-color-primary);
}
.sort-line :deep(.el-segmented__item-selected) {
  box-shadow: var(--el-box-shadow-lighter);
}
.add-sort:not(:disabled) {
  color: var(--mes-link-color);
}
</style>
