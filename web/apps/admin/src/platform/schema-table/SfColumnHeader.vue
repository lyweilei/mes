<script setup lang="ts">
import {
  Calendar,
  CaretBottom,
  Connection,
  Document,
  Grid,
  Hide,
  List,
  SortDown,
  SortUp,
  Tickets,
} from '@element-plus/icons-vue'
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'

import type { HeaderCommand } from './use-column-menu'

/** 增强表格的表头：点击弹出菜单（隐藏字段/列、按 A 到 Z / Z 到 A 排序、冻结至该列），有排序时显示箭头 */
defineProps<{
  title: string
  fieldType?: string
  sortable: boolean
  direction: 'asc' | 'desc' | null
  /** 该列已是最后一个左冻结列：冻结项变为取消冻结 */
  frozen: boolean
}>()
const emit = defineEmits<{ command: [command: HeaderCommand] }>()
const { t } = useI18n()
const menuOpen = ref(false)
const menuOptions = { modifiers: [{ name: 'offset', options: { offset: [0, 3] } }] }
</script>

<template>
  <el-dropdown
    trigger="click"
    placement="bottom-start"
    :show-arrow="false"
    :popper-options="menuOptions"
    popper-class="sf-column-menu"
    class="sf-column-header"
    :class="{ 'is-freeze-boundary': frozen }"
    @visible-change="menuOpen = $event"
    @command="(command: HeaderCommand) => emit('command', command)"
  >
    <span class="sf-column-header__title" :class="{ 'is-open': menuOpen }">
      <el-icon aria-hidden="true">
        <Connection v-if="fieldType === 'reference' || fieldType === 'multiReference'" />
        <List v-else-if="fieldType === 'select' || fieldType === 'multiSelect'" />
        <Calendar v-else-if="fieldType === 'date' || fieldType === 'datetime'" />
        <Tickets
          v-else-if="fieldType === 'integer' || fieldType === 'decimal' || fieldType === 'money'"
        />
        <Document v-else />
      </el-icon>
      <span class="tw:truncate">{{ title }}</span>
      <el-icon v-if="direction" class="tw:text-primary">
        <SortUp v-if="direction === 'asc'" />
        <SortDown v-else />
      </el-icon>
      <el-icon class="sf-column-header__caret" aria-hidden="true"><CaretBottom /></el-icon>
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
        <el-dropdown-item command="freeze" :icon="Grid" divided>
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
  @apply tw:w-full tw:cursor-pointer tw:select-none tw:align-middle;
}

.sf-column-header__title {
  @apply tw:box-border tw:flex tw:w-full tw:items-center tw:gap-1;
  height: 40px;
  padding: 0 6px 0 12px;
}

.sf-column-header__caret {
  margin-left: auto;
  width: 24px;
  height: 24px;
  border-radius: var(--el-border-radius-base);
  background: var(--el-fill-color);
  visibility: hidden;
}

.sf-column-header__title:is(:hover, :focus-visible, .is-open) .sf-column-header__caret {
  visibility: visible;
}

.sf-column-header__title.is-open .sf-column-header__caret {
  color: var(--el-color-primary);
  transform: rotate(180deg);
}
</style>

<style>
/* 表头触发区覆盖整格，保留 vxe 独立的列宽拖动手柄。 */
.vxe-header--column:has(.sf-column-header) {
  --vxe-ui-table-current-cell-padding: 0px;
}

/* 下拉层由 Element Plus 挂载到 body。 */
.el-popper.sf-column-menu {
  border: 0;
  border-radius: var(--mes-radius-md);
  box-shadow: var(--el-box-shadow);
  overflow: hidden;
}

.sf-column-menu .el-dropdown-menu {
  min-width: 160px;
  padding: 2px 0;
}

.sf-column-menu .el-dropdown-menu__item {
  padding: 0 12px;
  height: 40px;
  font-size: var(--el-font-size-base);
}

.sf-column-menu .el-dropdown-menu__item:not(.is-disabled) {
  color: var(--el-text-color-primary);
}

.sf-column-menu .el-dropdown-menu__item .el-icon {
  margin-right: 10px;
  font-size: var(--el-font-size-medium);
}

.sf-column-menu .el-dropdown-menu__item--divided {
  margin: 0;
  border-color: var(--el-border-color-lighter);
}
</style>
