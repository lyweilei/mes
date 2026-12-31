<script setup lang="ts">
// 动态列表的组件配置（FE-322）：数据源（主表或某个明细表）、列数、表头 / 序号 / 自适应行高、边框；
// 点选一列后设置列名、内容、格式与表头 / 明细行样式，可删除当前列。
import type { PrintColumn, PrintElementV2, PrintFieldsDto } from '@mes/api-client'
import { ElMessageBox } from 'element-plus'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import ContentInput from './ContentInput.vue'
import FormatFields from './FormatFields.vue'
import TextStyleFields from './TextStyleFields.vue'
import { imageFieldAccept, isMoneyContent } from './field-tree'
import { MAX_COLUMNS, patchColumn, removeColumn, resizeColumns } from './table-ops'

const props = defineProps<{
  element: PrintElementV2
  fields: PrintFieldsDto
  errors: ReadonlyMap<string, string>
  path: string
}>()
const emit = defineEmits<{ patch: [changes: Partial<PrintElementV2>] }>()

const { t } = useI18n()
const columns = computed(() => props.element.columns ?? [])
const source = computed(() => props.element.dataSource ?? 'main')
const index = ref(0)
const column = computed<PrintColumn | undefined>(() => columns.value[index.value])
const columnPath = computed(() => `columns[${index.value}]`)
const error = (key: string): string | undefined => props.errors.get(`${props.path}.${key}`)
const titleOf = (n: number): string => t('ui.kernel.print_designer.column_default', { n })
const sources = computed(() => ['main', ...props.fields.details.map((detail) => detail.key)])

watch(
  () => columns.value.length,
  (count) => {
    index.value = Math.min(index.value, Math.max(count - 1, 0))
  },
)

const setColumns = (next: PrintColumn[]): void => emit('patch', { columns: next })
const patchCurrent = (changes: Partial<PrintColumn>): void =>
  setColumns(patchColumn(columns.value, index.value, changes))

/** 换数据源：旧数据源的字段键在新数据源里没有意义，列内容一并清空 */
function setSource(value: string): void {
  emit('patch', {
    dataSource: value,
    columns: columns.value.map((item) => ({ ...item, content: '', format: 'default' })),
  })
}

async function removeCurrent(): Promise<void> {
  try {
    await ElMessageBox.confirm(
      t('ui.kernel.print_designer.column_delete_confirm'),
      t('ui.kernel.print_designer.type.dynamic_table'),
      { type: 'warning' },
    )
  } catch {
    return
  }
  setColumns(removeColumn(columns.value, index.value))
}

const contentAccept = computed(() =>
  column.value?.format === 'image' ? imageFieldAccept(false) : undefined,
)
</script>

<template>
  <div class="pdt">
    <el-form-item :label="t('ui.kernel.print_designer.data_source')" :error="error('dataSource')">
      <el-select :model-value="source" data-test="data-source" @change="setSource">
        <el-option
          v-for="key in sources"
          :key="key"
          :value="key"
          :label="key === 'main' ? t('ui.kernel.print_designer.group_main') : key"
        />
      </el-select>
    </el-form-item>
    <el-form-item :label="t('ui.kernel.print_designer.column_count')" :error="error('columns')">
      <el-input-number
        :model-value="columns.length"
        :min="1"
        :max="MAX_COLUMNS"
        :controls="false"
        data-test="column-count"
        @change="(v) => setColumns(resizeColumns(columns, v ?? columns.length, titleOf))"
      />
    </el-form-item>
    <el-form-item>
      <el-checkbox
        :model-value="element.showHeader !== false"
        data-test="show-header"
        @change="(v) => emit('patch', { showHeader: !!v })"
      >
        {{ t('ui.kernel.print_designer.show_header') }}
      </el-checkbox>
      <el-checkbox
        :model-value="element.showIndex === true"
        data-test="show-index"
        @change="(v) => emit('patch', { showIndex: !!v })"
      >
        {{ t('ui.kernel.print_designer.show_index') }}
      </el-checkbox>
      <el-checkbox
        :model-value="element.autoRowHeight === true"
        data-test="auto-row-height"
        @change="(v) => emit('patch', { autoRowHeight: !!v })"
      >
        {{ t('ui.kernel.print_designer.auto_row_height') }}
      </el-checkbox>
    </el-form-item>
    <el-form-item
      v-if="element.autoRowHeight !== true"
      :label="t('ui.kernel.print_designer.row_height')"
      :error="error('rowHeight')"
    >
      <el-input-number
        :model-value="element.rowHeight ?? 7"
        :min="3"
        :max="50"
        :controls="false"
        data-test="row-height"
        @change="(v) => emit('patch', { rowHeight: v ?? 7 })"
      />
    </el-form-item>
    <div class="pdt__row">
      <el-form-item :label="t('ui.kernel.print_designer.border_style')">
        <el-select
          :model-value="element.borderStyle ?? 'default'"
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

    <template v-if="column">
      <el-form-item :label="t('ui.kernel.print_designer.current_column')">
        <el-select v-model="index" data-test="current-column">
          <el-option
            v-for="(item, position) in columns"
            :key="position"
            :value="position"
            :label="`${position + 1}. ${item.title}`"
          />
        </el-select>
      </el-form-item>
      <el-form-item
        :label="t('ui.kernel.print_designer.column_title')"
        :error="error(`${columnPath}.title`)"
      >
        <el-input
          :model-value="column.title"
          maxlength="50"
          data-test="column-title"
          @input="(v: string) => patchCurrent({ title: v })"
        />
      </el-form-item>
      <el-form-item :label="t('ui.kernel.print_designer.content')">
        <ContentInput
          :model-value="column.content"
          :fields="fields"
          :scope="source"
          :accept="contentAccept"
          without-system
          :error="error(`${columnPath}.content`)"
          @update:model-value="(v) => patchCurrent({ content: v ?? '' })"
        />
      </el-form-item>
      <FormatFields
        :value="column"
        :formats="['default', 'number', 'date', 'qrcode', 'image']"
        :money="isMoneyContent(fields, column.content)"
        column
        @change="patchCurrent"
      />
      <div class="tw:font-bold tw:my-ui-xs">{{ t('ui.kernel.print_designer.header_style') }}</div>
      <TextStyleFields
        :value="column.headerStyle ?? { bold: true }"
        :default-font-size="14"
        simple
        @change="(changes) => patchCurrent({ headerStyle: { ...column?.headerStyle, ...changes } })"
      />
      <div class="tw:font-bold tw:my-ui-xs">{{ t('ui.kernel.print_designer.row_style') }}</div>
      <TextStyleFields
        :value="column.rowStyle ?? {}"
        :default-font-size="12"
        simple
        @change="(changes) => patchCurrent({ rowStyle: { ...column?.rowStyle, ...changes } })"
      />
      <el-button
        type="danger"
        plain
        size="small"
        :disabled="columns.length <= 1"
        data-test="column-remove"
        @click="removeCurrent"
      >
        {{ t('ui.kernel.print_designer.column_delete') }}
      </el-button>
    </template>
  </div>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.pdt__row {
  @apply tw:grid tw:grid-cols-2 tw:gap-x-ui-sm;
}

.pdt :deep(.el-input-number) {
  @apply tw:w-full;
}
</style>
