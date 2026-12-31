<script setup lang="ts">
import {
  Document,
  Hide,
  Link,
  List,
  Operation,
  Search,
  View,
  Calendar,
  Tickets,
} from '@element-plus/icons-vue'
import type { ListColumn, ListSchema } from '@mes/shared'
import { computed, ref, useTemplateRef } from 'vue'
import { useI18n } from 'vue-i18n'
import { fieldLabel } from '@/platform/schema-form/field-text'
import SfViewFields from './SfViewFields.vue'
import { pickableFields } from './table-columns'

const props = defineProps<{ schema: ListSchema }>()
const columns = defineModel<ListColumn[]>({ required: true })
const { t } = useI18n()
const action = (key: string) => t('ui.kernel.schema_table.column.' + key)
const fields = computed(() => pickableFields(props.schema))
const titles = computed(() => new Map(fields.value.map((f) => [f.key, fieldLabel(t, f)])))
const keyword = ref('')
const popover = useTemplateRef<{ hide: () => void }>('popover')
const selected = computed(() => new Map(columns.value.map((c) => [c.key, c])))
const rows = computed(() => {
  const keys = [
    ...selected.value.keys(),
    ...fields.value.map((f) => f.key).filter((k) => !selected.value.has(k)),
  ]
  return keys.filter((key) =>
    titles.value.get(key)?.toLowerCase().includes(keyword.value.trim().toLowerCase()),
  )
})
function icon(key: string) {
  switch (fields.value.find((f) => f.key === key)?.type) {
    case 'reference':
    case 'multiReference':
      return Link
    case 'select':
    case 'multiSelect':
      return List
    case 'date':
    case 'datetime':
      return Calendar
    case 'integer':
    case 'decimal':
    case 'money':
      return Tickets
    default:
      return Document
  }
}
function ordered(items: ListColumn[]) {
  const rank = (c: ListColumn) => (c.fixed === 'left' ? -1 : c.fixed === 'right' ? 1 : 0)
  return [...items].sort((a, b) => rank(a) - rank(b))
}
function toggle(key: string) {
  if (selected.value.has(key)) {
    if (columns.value.length > 1) columns.value = columns.value.filter((c) => c.key !== key)
  } else
    columns.value = ordered([
      ...columns.value,
      { key, width: props.schema.columns.find((c) => c.key === key)?.width },
    ])
}
function pin(key: string) {
  columns.value = ordered(
    columns.value.map((c) => (c.key === key ? { ...c, fixed: c.fixed ? null : 'left' } : c)),
  )
}
const dragging = ref('')
function drop(key: string) {
  const next = [...columns.value]
  const from = next.findIndex((c) => c.key === dragging.value)
  const to = next.findIndex((c) => c.key === key)
  dragging.value = ''
  if (from < 0 || to < 0 || from === to) return
  next.splice(to, 0, ...next.splice(from, 1))
  columns.value = ordered(next)
}
const open = ref(false)
const draft = ref<ListColumn[]>([])
function batch() {
  draft.value = columns.value.map((c) => ({ ...c }))
  popover.value?.hide()
  open.value = true
}
function confirm() {
  if (!draft.value.length) return
  columns.value = ordered(draft.value)
  open.value = false
}
</script>
<template>
  <el-popover
    ref="popover"
    trigger="click"
    placement="bottom-start"
    :show-arrow="false"
    :offset="4"
    :width="304"
    :popper-style="{ padding: 0 }"
    @hide="keyword = ''"
  >
    <template #reference
      ><el-button class="sf-column-picker__trigger" text :icon="Operation">{{
        t('ui.kernel.schema_table.action.fields')
      }}</el-button></template
    >
    <div class="field-picker">
      <header>
        {{ t('ui.kernel.schema_table.action.fields') }}
        <span>{{ columns.length }}/{{ fields.length }}</span>
        <el-button link class="batch-fields" @click="batch">{{ action('batch') }}</el-button>
      </header>
      <el-input
        v-model="keyword"
        clearable
        :prefix-icon="Search"
        :placeholder="t('ui.kernel.schema_table.view.field_search')"
      />
      <div class="items">
        <div
          v-for="key in rows"
          :key="key"
          class="item"
          :class="{ muted: !selected.has(key) }"
          :data-column="key"
          :draggable="selected.has(key)"
          @dragstart="dragging = key"
          @dragend="dragging = ''"
          @dragover.prevent
          @drop.prevent="drop(key)"
        >
          <svg width="12" height="16" viewBox="0 0 12 16" fill="currentColor" aria-hidden="true">
            <g v-for="y in [2, 8, 14]" :key="y">
              <circle cx="3" :cy="y" r="1.5" />
              <circle cx="9" :cy="y" r="1.5" />
            </g>
          </svg>
          <el-icon><component :is="icon(key)" /></el-icon>
          <span :title="titles.get(key)">{{ titles.get(key) }}</span>
          <el-button
            v-if="selected.has(key)"
            link
            class="pin"
            :type="selected.get(key)?.fixed ? 'primary' : 'default'"
            :title="action(selected.get(key)?.fixed ? 'unfreeze' : 'fixed_left')"
            @click="pin(key)"
          >
            <svg
              width="16"
              height="16"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              stroke-width="2"
              stroke-linejoin="round"
              stroke-linecap="round"
            >
              <path d="M15 2l7 7-3 1-5 5-1 5-9-9 5-1 5-5zM8.5 15.5L2 22" />
            </svg>
          </el-button>
          <el-button
            link
            class="visibility"
            :disabled="columns.length === 1 && selected.has(key)"
            :title="action(selected.has(key) ? 'hide' : 'show')"
            :icon="selected.has(key) ? View : Hide"
            @click="toggle(key)"
          />
        </div>
        <el-empty v-if="!rows.length" :image-size="40" :description="t('common.state.empty')" />
      </div>
    </div>
  </el-popover>
  <el-dialog
    v-model="open"
    class="sf-batch-fields"
    width="min(640px,94vw)"
    align-center
    append-to-body
    destroy-on-close
    :title="t('ui.kernel.schema_table.action.fields')"
  >
    <template #header
      ><strong>{{ t('ui.kernel.schema_table.action.fields') }}</strong
      ><small>{{ action('batch_hint') }}</small></template
    >
    <div class="batch-content">
      <SfViewFields
        v-model:columns="draft"
        batch
        section="columns"
        :schema="schema"
        :titles="titles"
        :allowed="[...titles.keys()]"
      />
    </div>
    <template #footer>
      <el-button @click="open = false">{{ t('common.action.cancel') }}</el-button>
      <el-button type="primary" :disabled="!draft.length" data-confirm-fields @click="confirm">{{
        t('common.action.confirm')
      }}</el-button>
    </template>
  </el-dialog>
</template>
<style scoped>
.field-picker {
  font-size: var(--el-font-size-base);
  color: var(--el-text-color-primary);
}
header,
.item {
  display: flex;
  align-items: center;
  gap: var(--mes-space-2);
  padding: 0 var(--mes-space-4);
}
header {
  height: 44px;
}
header span {
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-regular);
}
.batch-fields {
  margin-left: auto;
  color: var(--mes-link-color);
}
.field-picker :deep(.el-input__wrapper) {
  box-shadow: none;
  padding: 0 var(--mes-space-4);
}
.items {
  border-top: 1px solid var(--el-border-color-light);
  margin: var(--mes-space-2) 0;
  max-height: min(270px, 42vh);
  overflow: auto;
}
.item {
  height: 36px;
}
.item:hover,
.sf-column-picker__trigger[aria-expanded='true'] {
  background: var(--el-fill-color-light);
}
.sf-column-picker__trigger[aria-expanded='true'] {
  color: var(--el-color-primary);
}
.item > svg,
.muted {
  color: var(--el-text-color-placeholder);
}
.item[draggable='true'] > svg {
  cursor: grab;
}
.item span {
  flex: 1;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
.item .el-button {
  width: 30px;
  margin: 0;
  font-size: var(--el-font-size-medium);
}
strong {
  font-size: var(--el-font-size-large);
}
small {
  margin-left: var(--mes-space-3);
  color: var(--el-text-color-secondary);
}
.batch-content :deep(.panes) {
  height: min(480px, calc(100dvh - 160px));
  gap: var(--mes-space-4);
}
.batch-content :deep(.el-checkbox__label) {
  display: flex;
  align-items: center;
  gap: var(--mes-space-2);
}
</style>
