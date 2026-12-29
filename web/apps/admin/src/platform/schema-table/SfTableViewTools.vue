<script setup lang="ts">
// 增强表格工具栏里的「排序」弹层与「行高」下拉，状态由 SfTable 持有。
import { Sort } from '@element-plus/icons-vue'
import type { ListSchema, SortSpec } from '@mes/shared'
import { useI18n } from 'vue-i18n'

import SfSortConditions from './SfSortConditions.vue'

defineProps<{
  sort: SortSpec[]
  sortableFields: ListSchema['fields']
  rowHeight: number
  heights: number[]
}>()
const emit = defineEmits<{ 'update:sort': [sort: SortSpec[]]; height: [height: number] }>()
const { t } = useI18n()
</script>

<template>
  <el-popover
    trigger="click"
    placement="bottom-start"
    :width="450"
    :offset="4"
    :show-arrow="false"
    :popper-style="{ padding: 0 }"
  >
    <template #reference>
      <el-button class="sort-trigger" text :icon="Sort" :disabled="!sortableFields.length">
        <span v-if="sort.length" class="sort-count">{{ sort.length }}</span>{{
          t('ui.kernel.schema_table.action.sort')
        }}
      </el-button>
    </template>
    <div class="sort-picker">
      <header>{{ t('ui.kernel.schema_table.sort.title') }}</header>
      <section>
        <SfSortConditions
          :fields="sortableFields"
          :model-value="sort"
          @update:model-value="emit('update:sort', $event)"
        />
      </section>
    </div>
  </el-popover>
  <el-dropdown
    trigger="click"
    placement="bottom-start"
    :show-arrow="false"
    :offset="4"
    @command="emit('height', $event)"
  >
    <el-button class="height-trigger" text>
      <svg width="16" height="16" viewBox="0 0 16 16" aria-hidden="true">
        <path d="M4 2v12M1 5l3-3 3 3M1 11l3 3 3-3M9 2h6M9 14h6" fill="none" stroke="currentColor" />
        <rect
          x="9"
          :y="8 - (heights.indexOf(rowHeight) + 1) * 1.5"
          width="6"
          :height="(heights.indexOf(rowHeight) + 1) * 3"
          fill="currentColor"
        />
      </svg>
      {{ t('ui.kernel.schema_table.action.row_height') }}
    </el-button>
    <template #dropdown>
      <el-dropdown-menu class="height-menu">
        <el-dropdown-item
          v-for="(height, i) in heights"
          :key="height"
          :command="height"
          :data-height="height"
          :class="{ 'chosen-height': rowHeight === height }"
        >
          <svg width="16" height="16" viewBox="0 0 16 16" aria-hidden="true">
            <path
              d="M4 2v12M1 5l3-3 3 3M1 11l3 3 3-3M9 2h6M9 14h6"
              fill="none"
              stroke="currentColor"
            />
            <rect
              x="9"
              :y="8 - (i + 1) * 1.5"
              width="6"
              :height="(i + 1) * 3"
              fill="currentColor"
            />
          </svg>
          {{ t('ui.kernel.schema_table.view.height_' + height) }}
        </el-dropdown-item>
      </el-dropdown-menu>
    </template>
  </el-dropdown>
</template>

<style scoped>
.sort-count,
.height-trigger svg,
.height-menu svg {
  margin-right: var(--mes-space-1);
}
.sort-picker header {
  padding: var(--mes-space-3) var(--mes-space-5);
  border-bottom: 1px solid var(--el-border-color-light);
}
.sort-picker section {
  padding: var(--mes-space-4) var(--mes-space-5);
}
.height-menu :deep(.el-dropdown-menu__item) {
  padding: var(--mes-space-2) var(--mes-space-3);
  margin: var(--mes-space-1);
  border-radius: var(--el-border-radius-base);
}
.height-menu :deep(.chosen-height) {
  color: var(--el-color-primary);
  background: var(--el-fill-color-light);
}
</style>
