<script setup lang="ts">
// 静态表格的组件配置（FE-322）：行数列数（改小且会丢内容时二次确认）、边框；点选单元格后设置内容、格式、样式。
// 不支持合并单元格；行高列宽在画布上整体缩放时等比例变化。
import type { PrintCell, PrintElementV2, PrintFieldsDto } from '@mes/api-client'
import { ElMessageBox } from 'element-plus'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import ContentInput from './ContentInput.vue'
import FormatFields from './FormatFields.vue'
import TextStyleFields from './TextStyleFields.vue'
import { isMoneyContent } from './field-tree'
import { losesContent, MAX_COLUMNS, MAX_TABLE_ROWS, patchCell, resizeGrid } from './table-ops'

const props = defineProps<{
  element: PrintElementV2
  fields: PrintFieldsDto
  errors: ReadonlyMap<string, string>
  path: string
}>()
const emit = defineEmits<{ patch: [changes: Partial<PrintElementV2>] }>()

const { t } = useI18n()
const rows = computed(() => props.element.rows ?? 1)
const cols = computed(() => props.element.cols ?? 1)
const current = ref({ row: 0, col: 0 })
const cell = computed<PrintCell>(
  () => props.element.cells?.[current.value.row]?.[current.value.col] ?? {},
)
const cellPath = computed(() => `cells[${current.value.row}][${current.value.col}]`)
const error = (key: string): string | undefined => props.errors.get(`${props.path}.${key}`)

// 行列变少后，选中的单元格可能不存在了
watch([rows, cols], () => {
  current.value = {
    row: Math.min(current.value.row, rows.value - 1),
    col: Math.min(current.value.col, cols.value - 1),
  }
})

async function resize(nextRows: number, nextCols: number): Promise<void> {
  if (nextRows === rows.value && nextCols === cols.value) {
    return
  }
  const shrinks = nextRows < rows.value || nextCols < cols.value
  if (shrinks && losesContent(props.element, nextRows, nextCols)) {
    try {
      await ElMessageBox.confirm(
        t('ui.kernel.print_designer.shrink_confirm'),
        t('ui.kernel.print_designer.type.static_table'),
        { type: 'warning' },
      )
    } catch {
      return
    }
  }
  emit('patch', resizeGrid(props.element, nextRows, nextCols))
}

const patchSelected = (changes: Partial<PrintCell>): void =>
  emit('patch', { cells: patchCell(props.element, current.value.row, current.value.col, changes) })
</script>

<template>
  <div class="pst">
    <div class="pst__row">
      <el-form-item :label="t('ui.kernel.print_designer.rows')" :error="error('rows')">
        <el-input-number
          :model-value="rows"
          :min="1"
          :max="MAX_TABLE_ROWS"
          :controls="false"
          data-test="table-rows"
          @change="(v) => resize(v ?? rows, cols)"
        />
      </el-form-item>
      <el-form-item :label="t('ui.kernel.print_designer.cols')" :error="error('cols')">
        <el-input-number
          :model-value="cols"
          :min="1"
          :max="MAX_COLUMNS"
          :controls="false"
          data-test="table-cols"
          @change="(v) => resize(rows, v ?? cols)"
        />
      </el-form-item>
    </div>
    <div class="pst__row">
      <el-form-item :label="t('ui.kernel.print_designer.border_style')">
        <el-select
          :model-value="element.borderStyle ?? 'default'"
          data-test="border-style"
          @change="(v: string) => emit('patch', { borderStyle: v })"
        >
          <el-option
            v-for="name in ['default', 'light', 'none']"
            :key="name"
            :value="name"
            :label="t(`ui.kernel.print_designer.border_${name}`)"
          />
        </el-select>
      </el-form-item>
      <el-form-item :label="t('ui.kernel.print_designer.border_color')">
        <el-color-picker
          :model-value="element.borderColor ?? '#333333'"
          @change="(v: string | null) => emit('patch', { borderColor: v ?? '#333333' })"
        />
      </el-form-item>
    </div>

    <div class="tw:text-ui-xs tw:text-muted tw:mb-ui-xs">
      {{ t('ui.kernel.print_designer.cell_pick') }}
    </div>
    <div class="pst__grid" :style="{ gridTemplateColumns: `repeat(${Math.min(cols, 10)}, 1fr)` }">
      <template v-for="r in rows" :key="r">
        <button
          v-for="c in cols"
          :key="c"
          type="button"
          class="pst__cell"
          :class="{ 'is-current': current.row === r - 1 && current.col === c - 1 }"
          :data-cell="`${r - 1}-${c - 1}`"
          @click="current = { row: r - 1, col: c - 1 }"
        >
          {{ r }},{{ c }}
        </button>
      </template>
    </div>

    <div class="tw:font-bold tw:my-ui-sm" data-test="cell-title">
      {{ t('ui.kernel.print_designer.cell_title', { row: current.row + 1, col: current.col + 1 }) }}
    </div>
    <el-form-item :label="t('ui.kernel.print_designer.content')">
      <ContentInput
        :model-value="cell.content"
        :fields="fields"
        multiline
        :error="error(`${cellPath}.content`)"
        @update:model-value="(v) => patchSelected({ content: v ?? '' })"
      />
    </el-form-item>
    <FormatFields
      :value="cell"
      :formats="['default', 'number', 'date', 'qrcode']"
      :money="isMoneyContent(fields, cell.content)"
      @change="patchSelected"
    />
    <TextStyleFields
      :value="cell"
      :default-font-size="14"
      simple
      :error="error(`${cellPath}.fontSize`)"
      @change="patchSelected"
    />
  </div>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.pst__row {
  @apply tw:grid tw:grid-cols-2 tw:gap-x-ui-sm;
}

.pst :deep(.el-input-number) {
  @apply tw:w-full;
}

.pst__grid {
  @apply tw:grid tw:gap-[2px] tw:max-h-[160px] tw:overflow-auto;
}

.pst__cell {
  @apply tw:text-[10px] tw:py-[2px] tw:cursor-pointer tw:bg-white tw:[border:1px_solid_#dcdfe6];
}

.pst__cell.is-current {
  @apply tw:bg-[#ecf5ff] tw:[border-color:#409eff];
}
</style>
