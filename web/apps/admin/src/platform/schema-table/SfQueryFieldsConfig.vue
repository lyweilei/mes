<script setup lang="ts">
import { Document, Hide, Link, List, Operation, Search, View } from '@element-plus/icons-vue'
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'

const props = defineProps<{
  fields: { key: string; title: string; visible: boolean; type: string }[]
}>()
const emit = defineEmits<{ toggle: [key: string]; move: [from: string, to: string] }>()
const { t } = useI18n()
const keyword = ref('')
const dragging = ref('')
const matches = computed(() =>
  props.fields.filter((item) =>
    item.title.toLowerCase().includes(keyword.value.trim().toLowerCase()),
  ),
)
function drop(key: string) {
  if (dragging.value && dragging.value !== key) emit('move', dragging.value, key)
  dragging.value = ''
}
</script>

<template>
  <el-popover
    placement="bottom-end"
    trigger="click"
    :width="244"
    :offset="10"
    :popper-style="{ padding: '0' }"
    @hide="keyword = ''"
  >
    <template #reference>
      <el-button
        class="query-settings"
        :title="t('ui.kernel.schema_table.query.configure')"
        :icon="Operation"
      />
    </template>
    <div class="query-config">
      <header>
        {{ t('ui.kernel.schema_table.query.configure') }}
        <span>{{ fields.filter((f) => f.visible).length }} / {{ fields.length }}</span>
      </header>
      <el-input
        v-model="keyword"
        clearable
        :prefix-icon="Search"
        :placeholder="t('ui.kernel.schema_table.query.find')"
      />
      <div class="query-list">
        <button
          v-for="item in matches"
          :key="item.key"
          type="button"
          :data-field="item.key"
          :aria-pressed="item.visible"
          draggable="true"
          @dragstart="dragging = item.key"
          @dragend="dragging = ''"
          @dragover.prevent
          @drop.prevent="drop(item.key)"
          @click="emit('toggle', item.key)"
        >
          <svg width="12" height="16" viewBox="0 0 12 16" fill="currentColor" aria-hidden="true">
            <g v-for="y in [2, 8, 14]" :key="y">
              <circle cx="3" :cy="y" r="1.4" />
              <circle cx="9" :cy="y" r="1.4" />
            </g>
          </svg>
          <el-icon
            ><component
              :is="item.type === 'reference' ? Link : item.type === 'select' ? List : Document"
          /></el-icon>
          <span :title="item.title">{{ item.title }}</span>
          <el-icon><View v-if="item.visible" /><Hide v-else /></el-icon>
        </button>
        <p v-if="!matches.length">{{ t('common.state.empty') }}</p>
      </div>
    </div>
  </el-popover>
</template>

<style scoped>
.query-config {
  font-size: 14px;
  color: var(--el-text-color-primary);
}
header {
  padding: 12px 14px 4px;
}
header span {
  margin-left: 6px;
  color: var(--el-text-color-regular);
}
.query-config :deep(.el-input__wrapper) {
  box-shadow: none;
  padding: 0 14px;
}
.query-list {
  border-top: 1px solid var(--el-border-color-lighter);
  margin: 4px 0 10px;
  max-height: min(336px, 45vh);
  overflow: auto;
}
.query-list > button {
  display: flex;
  align-items: center;
  gap: 6px;
  width: 100%;
  height: 36px;
  padding: 0 16px;
  border: 0;
  background: transparent;
  color: inherit;
  font: inherit;
  cursor: pointer;
}
.query-list > button:hover {
  background: var(--el-fill-color-light);
}
.query-list > button[aria-pressed='false'],
p {
  color: var(--el-text-color-placeholder);
}
.query-list > button span {
  flex: 1;
  text-align: left;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
.query-list svg {
  cursor: grab;
  margin-right: 2px;
}
.query-list .el-icon {
  font-size: 16px;
}
p {
  text-align: center;
}
</style>
