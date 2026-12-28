<script setup lang="ts">
import { Hide, Lock, SortDown, SortUp } from '@element-plus/icons-vue'
import { useI18n } from 'vue-i18n'

import type { HeaderCommand } from './use-column-menu'

/** 增强表格的表头：点击弹出菜单（隐藏字段/列、按 A 到 Z / Z 到 A 排序、冻结至该列），有排序时显示箭头 */
defineProps<{
  title: string
  sortable: boolean
  direction: 'asc' | 'desc' | null
  /** 该列已是最后一个左冻结列：冻结项变为取消冻结 */
  frozen: boolean
}>()
const emit = defineEmits<{ command: [command: HeaderCommand] }>()
const { t } = useI18n()
</script>

<template>
  <el-dropdown
    trigger="click"
    class="sf-column-header"
    @command="(command: HeaderCommand) => emit('command', command)"
  >
    <span class="sf-column-header__title">
      <span class="tw:truncate">{{ title }}</span>
      <el-icon v-if="direction" class="tw:text-primary">
        <SortUp v-if="direction === 'asc'" />
        <SortDown v-else />
      </el-icon>
    </span>
    <template #dropdown>
      <el-dropdown-menu>
        <el-dropdown-item command="hide" :icon="Hide">
          {{ t('ui.kernel.schema_table.column.hide') }}
        </el-dropdown-item>
        <el-dropdown-item command="asc" :icon="SortUp" :disabled="!sortable" divided>
          {{ t('ui.kernel.schema_table.column.sort_asc') }}
        </el-dropdown-item>
        <el-dropdown-item command="desc" :icon="SortDown" :disabled="!sortable">
          {{ t('ui.kernel.schema_table.column.sort_desc') }}
        </el-dropdown-item>
        <el-dropdown-item command="freeze" :icon="Lock" divided>
          {{
            frozen
              ? t('ui.kernel.schema_table.column.unfreeze')
              : t('ui.kernel.schema_table.column.freeze_to')
          }}
        </el-dropdown-item>
      </el-dropdown-menu>
    </template>
  </el-dropdown>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.sf-column-header {
  @apply tw:w-full tw:cursor-pointer tw:select-none;
}

.sf-column-header__title {
  @apply tw:flex tw:w-full tw:items-center tw:gap-1 tw:outline-none;
}
</style>
