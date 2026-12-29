<script setup lang="ts">
// SfTable 的表格主体：勾选列、数据列、行操作列；查询、选择与偏好状态都由 SfTable 持有。
import { List } from '@element-plus/icons-vue'
import type { RecordData, ListSchema } from '@mes/shared'
import type { VxeTableInstance } from 'vxe-table'
import { computed, useTemplateRef } from 'vue'
import { useI18n } from 'vue-i18n'

import SfColumnHeader from './SfColumnHeader.vue'
import SfSeqCell from './SfSeqCell.vue'
import SfTableCell from './SfTableCell.vue'
import { MIN_COLUMN_WIDTH, type buildColumns } from './table-columns'

const props = defineProps<{
  schema: ListSchema
  tableKey: number
  enhanced?: boolean
  selectable?: boolean
  rows: RecordData[]
  loading: boolean
  columns: ReturnType<typeof buildColumns>
  rowHeight: number
  /** 当前行高档位对应的像素值 */
  rowPixels: number | undefined
  heights: number[]
  initialSort: unknown
  page: number
  pageSize: number
  sortDirection: (key: string) => 'asc' | 'desc' | null | undefined
  isFreezeBoundary: (key: string) => boolean
}>()
const emit = defineEmits<{
  sortChange: [event: { field: string; order: string | null }]
  selectionChange: []
  columnResize: [event: never]
  headerCommand: [key: string, command: never]
  toggleRow: [row: RecordData, checked: boolean]
  toggleAll: [checked: boolean]
}>()
const { t } = useI18n()
const grid = useTemplateRef<VxeTableInstance>('grid')
const hasFrozenColumns = computed(() => props.columns.some((column) => column.fixed === 'left'))

defineExpose({ table: grid })
</script>

<template>
  <div :class="enhanced ? 'sf-table__viewport' : 'tw:contents'">
    <vxe-table
      ref="grid"
      :key="`${schema.listCode}:${schema.revision}:${tableKey}`"
      :height="enhanced ? 'auto' : undefined"
      :cell-config="enhanced ? { height: rowPixels } : undefined"
      :header-cell-config="enhanced ? { height: 40 } : undefined"
      :data="rows"
      :loading="loading"
      :row-config="{ keyField: 'id', isHover: true }"
      :checkbox-config="{ reserve: true, highlight: enhanced }"
      :column-config="{ resizable: true }"
      :sort-config="{ remote: true, trigger: 'default', defaultSort: initialSort }"
      :empty-text="t('common.state.empty')"
      :border="enhanced ? 'inner' : true"
      show-overflow
      class="sf-table__grid"
      :class="{
        'has-frozen-columns': enhanced && hasFrozenColumns,
        'compact-rows': enhanced && rowHeight === heights[0],
      }"
      @sort-change="emit('sortChange', $event)"
      @checkbox-change="emit('selectionChange')"
      @checkbox-all="emit('selectionChange')"
      @column-resizable-change="emit('columnResize', $event)"
    >
      <vxe-column
        v-if="selectable"
        type="checkbox"
        :width="enhanced ? 44 : 48"
        fixed="left"
        align="center"
      >
        <template v-if="enhanced" #checkbox="{ row, $rowIndex, checked, indeterminate }">
          <el-checkbox
            v-if="!row"
            :model-value="checked"
            :indeterminate="indeterminate"
            @change="emit('toggleAll', Boolean($event))"
          />
          <SfSeqCell
            v-else
            :no="(page - 1) * pageSize + $rowIndex + 1"
            :checked="checked"
            @change="emit('toggleRow', row as RecordData, $event)"
          />
        </template>
      </vxe-column>
      <vxe-column
        v-for="column in columns"
        :key="column.key"
        :field="column.key"
        :title="column.title"
        :width="column.width"
        :min-width="column.width ? undefined : enhanced ? 168 : MIN_COLUMN_WIDTH"
        :fixed="column.fixed"
        :sortable="column.sortable && !enhanced"
        :align="column.align"
      >
        <template v-if="enhanced" #header>
          <SfColumnHeader
            :field-type="column.field.type"
            :title="column.title"
            :sortable="column.sortable"
            :direction="sortDirection(column.key)"
            :frozen="isFreezeBoundary(column.key)"
            @command="emit('headerCommand', column.key, $event)"
          />
        </template>
        <template #default="{ row }">
          <SfTableCell :field="column.field" :row="row" />
        </template>
      </vxe-column>
      <vxe-column
        v-if="$slots.rowActions"
        :title="t('common.label.actions')"
        fixed="right"
        :width="enhanced ? 216 : undefined"
        :min-width="MIN_COLUMN_WIDTH"
      >
        <template v-if="enhanced" #header>
          <span class="tw:flex tw:items-center tw:gap-1">
            <el-icon aria-hidden="true"><List /></el-icon>
            {{ t('common.label.actions') }}
          </span>
        </template>
        <template #default="{ row }">
          <slot name="rowActions" :row="row" />
        </template>
      </vxe-column>
    </vxe-table>
  </div>
</template>

<style scoped src="./SfTableGrid.css"></style>
