<script setup lang="ts">
import type { FieldDefinitionDto } from '@mes/api-client'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import DefaultValueInput from './DefaultValueInput.vue'
import {
  MAX_COLUMN_WIDTH_HINT,
  moveDetailColumn,
  type DetailDeclared,
  type DetailDraft,
} from './detail-draft'
import { fieldName, fieldTypeLabelKey } from './field-labels'

/**
 * 明细子表的列设计（F-K02，ADR 0057 / 0058）：每张业务模块声明的子表一块，列可上下移动、
 * 隐藏、只读、设列宽与新增行的默认值。子表本身与可用的列由模块声明，这里不增删。
 * 错误按后端路径（`details[0].columns[1].width`）显示在对应控件下。
 */
const props = defineProps<{
  /** 业务模块声明的子表，与 `modelValue` 一一对应 */
  declared: readonly DetailDeclared[]
  /** 子表键 → 行对象的字段清单 */
  fields: ReadonlyMap<string, readonly FieldDefinitionDto[]>
  errors: ReadonlyMap<string, string>
  disabled?: boolean
}>()
const details = defineModel<DetailDraft[]>({ required: true })

const { t, te } = useI18n()

const declaredByKey = computed(() => new Map(props.declared.map((detail) => [detail.key, detail])))

function titleOf(detail: DetailDraft): string {
  const declared = declaredByKey.value.get(detail.key)
  if (declared?.title) {
    return declared.title
  }
  return declared?.titleKey && te(declared.titleKey) ? t(declared.titleKey) : detail.key
}

const fieldOf = (detailKey: string, key: string): FieldDefinitionDto | undefined =>
  props.fields.get(detailKey)?.find((field) => field.key === key)

function typeLabel(detailKey: string, key: string): string {
  const field = fieldOf(detailKey, key)
  return field ? t(fieldTypeLabelKey(field.type)) : key
}

function labelOf(detailKey: string, key: string): string {
  const field = fieldOf(detailKey, key)
  return field ? fieldName(t, field) : key
}
</script>

<template>
  <div v-if="details.some((detail) => !detail.undeclared)" class="form-detail">
    <div class="form-detail__heading">{{ t('ui.kernel.form_design.details') }}</div>
    <el-alert
      v-if="errors.get('details')"
      type="error"
      :closable="false"
      :title="errors.get('details')"
    />
    <template v-for="(detail, di) in details" :key="detail.key">
      <el-card v-if="!detail.undeclared" shadow="never">
        <template #header>{{ titleOf(detail) }}</template>
        <el-alert
          v-if="errors.get(`details[${di}].columns`)"
          type="error"
          :closable="false"
          :title="errors.get(`details[${di}].columns`)"
          class="form-detail__alert"
        />
        <el-table :data="detail.columns" row-key="key" size="small">
          <el-table-column :label="t('ui.kernel.form_design.column.field')" min-width="170">
            <template #default="{ row }">
              {{ labelOf(detail.key, row.key) }}
              <el-tag
                v-if="fieldOf(detail.key, row.key)?.required"
                size="small"
                type="danger"
                class="form-detail__tag"
              >
                {{ t('ui.kernel.field_manage.column.required') }}
              </el-tag>
            </template>
          </el-table-column>
          <el-table-column :label="t('ui.kernel.field_manage.column.type')" width="100">
            <template #default="{ row }">
              {{ typeLabel(detail.key, row.key) }}
            </template>
          </el-table-column>
          <el-table-column :label="t('ui.kernel.form_design.column.hidden')" width="70">
            <template #default="{ row }">
              <el-checkbox v-model="row.hidden" :disabled="disabled" />
            </template>
          </el-table-column>
          <el-table-column :label="t('ui.kernel.form_design.column.readonly')" width="90">
            <template #default="{ row }">
              <el-checkbox v-model="row.readonly" :disabled="disabled" />
            </template>
          </el-table-column>
          <el-table-column :label="t('ui.kernel.form_design.column.width')" width="130">
            <template #default="{ row, $index }">
              <el-form-item
                :error="errors.get(`details[${di}].columns[${$index}].width`)"
                class="form-detail__cell"
              >
                <el-input-number
                  v-model="row.width"
                  :min="1"
                  :max="MAX_COLUMN_WIDTH_HINT"
                  :controls="false"
                  :value-on-clear="null"
                  :disabled="disabled"
                />
              </el-form-item>
            </template>
          </el-table-column>
          <el-table-column
            :label="t('ui.kernel.form_design.column.row_default_value')"
            min-width="200"
          >
            <template #default="{ row, $index }">
              <el-form-item
                :error="errors.get(`details[${di}].columns[${$index}].defaultValue`)"
                class="form-detail__cell"
              >
                <DefaultValueInput
                  v-if="fieldOf(detail.key, row.key)"
                  v-model="row.defaultValue"
                  :field="fieldOf(detail.key, row.key)!"
                  :disabled="disabled"
                />
              </el-form-item>
            </template>
          </el-table-column>
          <el-table-column
            v-if="!disabled"
            :label="t('common.label.actions')"
            width="130"
            fixed="right"
          >
            <template #default="{ $index }">
              <el-button
                link
                :disabled="$index === 0"
                @click="moveDetailColumn(detail, $index, -1)"
              >
                {{ t('ui.kernel.form_design.move_up') }}
              </el-button>
              <el-button
                link
                :disabled="$index === detail.columns.length - 1"
                @click="moveDetailColumn(detail, $index, 1)"
              >
                {{ t('ui.kernel.form_design.move_down') }}
              </el-button>
            </template>
          </el-table-column>
        </el-table>
      </el-card>
    </template>
  </div>
</template>

<style scoped>
.form-detail {
  display: flex;
  flex-direction: column;
  gap: var(--el-spacing-md, 12px);
  margin-top: var(--el-spacing-md, 12px);
}

.form-detail__heading {
  font-weight: 600;
}

.form-detail__cell {
  margin-bottom: 0;
}

.form-detail__tag {
  margin-left: var(--el-spacing-xs, 4px);
}

.form-detail__alert {
  margin-bottom: var(--el-spacing-sm, 8px);
}
</style>
