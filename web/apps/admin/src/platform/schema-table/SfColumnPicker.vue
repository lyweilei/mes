<script setup lang="ts">
import type { ListColumn, ListSchema } from '@mes/shared'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import { fieldLabel } from '@/platform/schema-form/field-text'

import { defaultColumns, pickableFields } from './table-columns'

/**
 * 列设置（契约 §5.2、F-K03）：选择显示哪些列、调整顺序、冻结到左 / 右，可恢复默认。
 * 取值是有序的列设置（含宽度，宽度由表头拖拽改变）；未显示的字段排在后面，勾选后追加到末尾。
 */
const props = defineProps<{ schema: ListSchema }>()
const columns = defineModel<ListColumn[]>({ required: true })

const { t } = useI18n()

const labels = computed(
  () => new Map(pickableFields(props.schema).map((f) => [f.key, fieldLabel(t, f)])),
)
const hidden = computed(() =>
  pickableFields(props.schema).filter((f) => !columns.value.some((c) => c.key === f.key)),
)

/** 至少保留一列 */
const isLast = (key: string) => columns.value.length === 1 && columns.value[0]?.key === key

function show(key: string, shown: boolean) {
  columns.value = shown
    ? [...columns.value, { key }]
    : columns.value.filter((column) => column.key !== key)
}

function move(index: number, offset: -1 | 1) {
  const target = index + offset
  if (target < 0 || target >= columns.value.length) {
    return
  }
  const next = [...columns.value]
  const [item] = next.splice(index, 1)
  next.splice(target, 0, item as ListColumn)
  columns.value = next
}

function freeze(index: number, value: string) {
  columns.value = columns.value.map((column, i) =>
    i === index
      ? { ...column, fixed: value === 'left' || value === 'right' ? value : null }
      : column,
  )
}

function restore() {
  columns.value = defaultColumns(props.schema)
}
</script>

<template>
  <el-popover trigger="click" placement="bottom-end" :width="360">
    <template #reference>
      <el-button class="sf-column-picker__trigger">
        {{ t('ui.kernel.schema_table.action.columns') }}
      </el-button>
    </template>
    <div class="sf-column-picker__list">
      <div
        v-for="(column, index) in columns"
        :key="column.key"
        class="sf-column-picker__row"
        :data-column="column.key"
      >
        <el-checkbox
          :model-value="true"
          :label="labels.get(column.key)"
          :disabled="isLast(column.key)"
          @change="show(column.key, false)"
        />
        <el-button link :disabled="index === 0" data-move="up" @click="move(index, -1)">
          {{ t('ui.kernel.schema_table.column.move_up') }}
        </el-button>
        <el-button
          link
          :disabled="index === columns.length - 1"
          data-move="down"
          @click="move(index, 1)"
        >
          {{ t('ui.kernel.schema_table.column.move_down') }}
        </el-button>
        <el-select
          :model-value="column.fixed ?? 'none'"
          size="small"
          class="sf-column-picker__fixed"
          @update:model-value="freeze(index, $event)"
        >
          <el-option value="none" :label="t('ui.kernel.schema_table.column.fixed_none')" />
          <el-option value="left" :label="t('ui.kernel.schema_table.column.fixed_left')" />
          <el-option value="right" :label="t('ui.kernel.schema_table.column.fixed_right')" />
        </el-select>
      </div>
      <div
        v-for="field in hidden"
        :key="field.key"
        class="sf-column-picker__row"
        :data-column="field.key"
      >
        <el-checkbox
          :model-value="false"
          :label="labels.get(field.key)"
          @change="show(field.key, true)"
        />
      </div>
    </div>
    <el-button link type="primary" class="sf-column-picker__restore" @click="restore">
      {{ t('ui.kernel.schema_table.action.restore_columns') }}
    </el-button>
  </el-popover>
</template>

<style scoped>
.sf-column-picker__list {
  max-height: 360px;
  overflow-y: auto;
}

.sf-column-picker__row {
  display: flex;
  gap: var(--el-spacing-xs, 4px);
  align-items: center;
}

.sf-column-picker__row :deep(.el-checkbox) {
  flex: 1;
}

.sf-column-picker__fixed {
  width: 80px;
}
</style>
