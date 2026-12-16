<script setup lang="ts">
// 明细表的列编辑（FE-301）：每列选明细行字段、表头、列宽（留空为自动平分）、对齐，可上下移动。
import type { PrintTableColumn } from '@mes/api-client'
import { useI18n } from 'vue-i18n'

import { ALIGNS, columnsFor, MAX_COLUMNS } from './layout-model'

const columns = defineModel<PrintTableColumn[]>({ required: true })
defineProps<{
  /** 所选明细表的可选列 */
  fields: readonly { key: string; label: string }[]
  /** 列错误的路径前缀，如 `elements[2].columns` */
  path: string
  errors: ReadonlyMap<string, string>
}>()

const { t } = useI18n()

function update(index: number, patch: Partial<PrintTableColumn>): void {
  columns.value = columns.value.map((column, i) => (i === index ? { ...column, ...patch } : column))
}

function onField(index: number, key: string, fields: readonly { key: string; label: string }[]) {
  const label = fields.find((field) => field.key === key)?.label ?? ''
  const current = columns.value[index]
  update(index, { fieldKey: key, title: current?.title ? current.title : label })
}

function move(index: number, offset: number): void {
  const target = index + offset
  const next = [...columns.value]
  const [moved] = next.splice(index, 1)
  if (moved && target >= 0 && target <= next.length) {
    next.splice(target, 0, moved)
    columns.value = next
  }
}
</script>

<template>
  <div class="pd-columns">
    <div v-for="(column, index) in columns" :key="index" class="pd-columns__row">
      <el-select
        :model-value="column.fieldKey"
        filterable
        size="small"
        @update:model-value="(value: string) => onField(index, value, fields)"
      >
        <el-option v-for="f in fields" :key="f.key" :value="f.key" :label="f.label" />
      </el-select>
      <el-input
        :model-value="column.title"
        size="small"
        :placeholder="t('ui.kernel.print_design.prop.column_title')"
        @update:model-value="(value: string) => update(index, { title: value })"
      />
      <el-input-number
        :model-value="column.width ?? undefined"
        size="small"
        :min="1"
        :precision="1"
        :placeholder="t('ui.kernel.print_design.prop.column_width_auto')"
        controls-position="right"
        @update:model-value="(value: number | undefined) => update(index, { width: value ?? null })"
      />
      <el-select
        :model-value="column.align ?? 'left'"
        size="small"
        @update:model-value="(value: string) => update(index, { align: value })"
      >
        <el-option
          v-for="align in ALIGNS"
          :key="align"
          :value="align"
          :label="t(`ui.kernel.print_design.align.${align}`)"
        />
      </el-select>
      <div class="pd-columns__ops">
        <el-button size="small" link :disabled="index === 0" @click="move(index, -1)">
          {{ t('ui.kernel.print_design.move_up') }}
        </el-button>
        <el-button
          size="small"
          link
          :disabled="index === columns.length - 1"
          @click="move(index, 1)"
        >
          {{ t('ui.kernel.print_design.move_down') }}
        </el-button>
        <el-button
          size="small"
          type="danger"
          link
          @click="columns = columns.filter((_, i) => i !== index)"
        >
          {{ t('common.action.delete') }}
        </el-button>
      </div>
      <template v-for="name in ['title', 'fieldKey', 'width']" :key="name">
        <div v-if="errors.get(`${path}[${index}].${name}`)" class="pd-columns__error">
          {{ errors.get(`${path}[${index}].${name}`) }}
        </div>
      </template>
    </div>
    <div class="pd-columns__actions">
      <el-button
        size="small"
        :disabled="columns.length >= MAX_COLUMNS"
        data-test="add-column"
        @click="columns = [...columns, { title: '', fieldKey: '' }]"
      >
        {{ t('ui.kernel.print_design.add_column') }}
      </el-button>
      <el-button
        size="small"
        :disabled="fields.length === 0"
        data-test="generate-columns"
        @click="columns = columnsFor(fields)"
      >
        {{ t('ui.kernel.print_design.generate_columns') }}
      </el-button>
    </div>
  </div>
</template>

<style scoped>
.pd-columns {
  width: 100%;
}

.pd-columns__row {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: var(--el-spacing-xs, 4px);
  align-items: center;
  padding-bottom: var(--el-spacing-sm, 8px);
  margin-bottom: var(--el-spacing-sm, 8px);
  border-bottom: 1px dashed var(--el-border-color-lighter);
}

.pd-columns__ops {
  grid-column: 1 / -1;
}

.pd-columns__error {
  grid-column: 1 / -1;
  font-size: var(--el-font-size-extra-small);
  color: var(--el-color-danger);
}

.pd-columns__actions {
  display: flex;
  gap: var(--el-spacing-xs, 4px);
}
</style>
