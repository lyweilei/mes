<script setup lang="ts">
import { MoreFilled, Plus, EditPen, CopyDocument, Delete } from '@element-plus/icons-vue'
import { useI18n } from 'vue-i18n'
import type { SavedView } from './types'
defineProps<{ tabList: SavedView[]; currentId: string }>()
const emit = defineEmits<{
  select: [id: string]
  edit: [view: SavedView, copy?: boolean]
  remove: [view: SavedView]
  create: []
}>()
const { t } = useI18n()
</script>
<template>
  <div
    v-for="view in tabList"
    :key="view.id"
    class="view-tab"
    :class="{ 'is-current': view.id === currentId }"
  >
    <button type="button" :aria-pressed="view.id === currentId" @click="emit('select', view.id)">
      <svg
        width="16"
        height="16"
        viewBox="0 0 16 16"
        aria-hidden="true"
        :style="{
          color: [
            'var(--el-text-color-primary)',
            'var(--el-color-primary)',
            'var(--mes-link-color)',
            'var(--el-color-warning)',
            'var(--el-color-danger)',
          ][view.settings?.icon ?? 0],
        }"
      >
        <rect x="1" y="1" width="14" height="14" rx="3" fill="currentColor" />
        <path
          d="M4 5h8M4 8h6M4 11h3"
          fill="none"
          stroke="var(--el-bg-color)"
          stroke-width="1.4"
          stroke-linecap="round"
        />
      </svg>
      {{ view.name }}
    </button>
    <el-dropdown trigger="click" placement="bottom" :show-arrow="false" :offset="8">
      <button type="button" :aria-label="view.name + ' ' + t('ui.kernel.schema_table.view.label')">
        <el-icon class="view-menu"><MoreFilled /></el-icon>
      </button>
      <template #dropdown>
        <el-dropdown-menu class="view-actions">
          <el-dropdown-item
            :icon="EditPen"
            :disabled="!view.editable"
            @click="emit('edit', view)"
            >{{ t('common.action.edit') }}</el-dropdown-item
          >
          <el-dropdown-item divided :icon="CopyDocument" @click="emit('edit', view, true)">{{
            t('ui.kernel.schema_table.view.copy')
          }}</el-dropdown-item>
          <el-dropdown-item
            divided
            :icon="Delete"
            :disabled="!view.id || !view.editable"
            @click="emit('remove', view)"
            >{{ t('common.action.delete') }}</el-dropdown-item
          >
        </el-dropdown-menu>
      </template>
    </el-dropdown>
  </div>
  <button
    type="button"
    class="view-add"
    :title="t('ui.kernel.schema_table.view.save_as')"
    @click="emit('create')"
  >
    <el-icon><Plus /></el-icon>
  </button>
</template>
<style scoped>
.view-tab,
button {
  display: flex;
  align-items: center;
  white-space: nowrap;
  gap: 8px;
}
button {
  appearance: none;
  border: 0;
  background: transparent;
  padding: 0;
  font: inherit;
  color: inherit;
  cursor: pointer;
  font-size: var(--el-font-size-base);
}
.view-tab {
  height: 100%;
  gap: 4px;
}
.view-tab :deep(.el-dropdown button) {
  justify-content: center;
  width: 22px;
  height: 28px;
  color: var(--el-text-color-regular);
}
.view-add {
  font-size: 16px;
  color: var(--el-text-color-primary);
}
.view-add :deep(svg) {
  stroke: currentColor;
  stroke-width: 48;
}
.view-tab::after {
  content: '';
  height: 24px;
  border-right: 1px solid var(--el-border-color-light);
}
.view-tab > button {
  box-sizing: border-box;
  height: 100%;
  position: relative;
}
.view-tab.is-current > button {
  color: var(--el-color-primary);
  font-weight: 600;
}
.view-tab.is-current > button::after {
  content: '';
  position: absolute;
  inset: auto 0 0;
  height: 2px;
  background: currentColor;
}
button:hover {
  color: var(--el-color-primary);
}
.view-menu {
  transform: rotate(90deg);
  font-size: 12px;
}

.view-actions {
  padding: 0;
}
.view-actions :deep(.el-dropdown-menu__item) {
  height: 40px;
  padding: 0 16px;
}
.view-actions :deep(.el-dropdown-menu__item--divided) {
  margin: 0;
}
</style>
