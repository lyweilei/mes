<script setup lang="ts">
import type { FieldDefinitionDto } from '@mes/api-client'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import DefaultValueInput from './DefaultValueInput.vue'
import FormUnplacedFields from './FormUnplacedFields.vue'
import { fieldName, fieldTypeLabelKey } from './field-labels'
import {
  MAX_COLUMNS,
  MAX_GROUPS,
  MAX_GROUP_TITLE_LENGTH,
  addField,
  addGroup,
  groupColumns,
  moveField,
  moveFieldToGroup,
  moveGroup,
  removeField,
  removeGroup,
  unplacedKeys,
  type FormDraft,
} from './form-draft'

/**
 * 表单设计的分组与字段摆放（F-K02）：分组增删 / 排序 / 列数，字段上下移动、移到别的分组、
 * 隐藏 / 只读 / 跨列 / 默认值。还没放置的字段显示在底部，可加入任一分组（不放置的字段渲染时追加到最后一个分组，ADR 0043 #2）。
 * 错误按后端路径（`groups[0].fields[1].span`…）显示在对应控件下。
 */
const props = defineProps<{
  /** 对象的全部字段（含预置与自定义） */
  fields: readonly FieldDefinitionDto[]
  /** 路径 → 错误文案 */
  errors: ReadonlyMap<string, string>
  disabled?: boolean
}>()
const draft = defineModel<FormDraft>({ required: true })

const { t } = useI18n()

const columnOptions = Array.from({ length: MAX_COLUMNS }, (_, index) => index + 1)
const fieldMap = computed(() => new Map(props.fields.map((field) => [field.key, field])))
const unplaced = computed(() =>
  unplacedKeys(
    draft.value,
    props.fields.map((field) => field.key),
  ),
)
const groupOptions = computed(() =>
  draft.value.groups.map((group, index) => ({ index, label: group.title || group.code })),
)

const labelOf = (key: string): string => {
  const field = fieldMap.value.get(key)
  return field ? fieldName(t, field) : key
}
const typeOf = (key: string): string => {
  const field = fieldMap.value.get(key)
  return field ? t(fieldTypeLabelKey(field.type)) : ''
}
const isRequired = (key: string): boolean => fieldMap.value.get(key)?.required === true

function onGroupAdd(): void {
  addGroup(
    draft.value,
    t('ui.kernel.form_design.group_default_title', { n: draft.value.groups.length + 1 }),
  )
}

function onMoveTo(from: number, index: number, to: number): void {
  moveFieldToGroup(draft.value, from, index, to)
}
</script>

<template>
  <div class="form-layout">
    <el-card
      v-for="(group, gi) in draft.groups"
      :key="gi"
      shadow="never"
      class="form-layout__group"
    >
      <template #header>
        <div class="form-layout__head">
          <el-form-item
            class="form-layout__title"
            :error="errors.get(`groups[${gi}].title`)"
            :label="t('ui.kernel.form_design.group_title')"
          >
            <el-input
              v-model="group.title"
              :disabled="disabled"
              :maxlength="MAX_GROUP_TITLE_LENGTH"
            />
          </el-form-item>
          <el-form-item
            class="form-layout__code"
            :error="errors.get(`groups[${gi}].code`)"
            :label="t('ui.kernel.form_design.group_code')"
          >
            <el-input v-model="group.code" :disabled="disabled" maxlength="30" />
          </el-form-item>
          <el-form-item
            class="form-layout__cols"
            :error="errors.get(`groups[${gi}].columns`)"
            :label="t('ui.kernel.form_design.group_columns')"
          >
            <el-select v-model="group.columns" clearable :disabled="disabled">
              <el-option
                v-for="n in columnOptions"
                :key="n"
                :value="n"
                :label="t('ui.kernel.form_design.columns_n', { n })"
              />
            </el-select>
          </el-form-item>
          <div v-if="!disabled" class="form-layout__ops">
            <el-button link :disabled="gi === 0" @click="moveGroup(draft, gi, -1)">
              {{ t('ui.kernel.form_design.move_up') }}
            </el-button>
            <el-button
              link
              :disabled="gi === draft.groups.length - 1"
              @click="moveGroup(draft, gi, 1)"
            >
              {{ t('ui.kernel.form_design.move_down') }}
            </el-button>
            <el-button link type="danger" @click="removeGroup(draft, gi)">
              {{ t('common.action.delete') }}
            </el-button>
          </div>
        </div>
      </template>
      <el-alert
        v-if="errors.get(`groups[${gi}].fields`)"
        type="error"
        :closable="false"
        :title="errors.get(`groups[${gi}].fields`)"
        class="form-layout__alert"
      />
      <el-table :data="group.fields" row-key="key" size="small" :show-header="true">
        <el-table-column :label="t('ui.kernel.form_design.column.field')" min-width="170">
          <template #default="{ row }">
            {{ labelOf(row.key) }}
            <el-tag v-if="isRequired(row.key)" size="small" type="danger" class="form-layout__tag">
              {{ t('ui.kernel.field_manage.column.required') }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column :label="t('ui.kernel.field_manage.column.type')" width="100">
          <template #default="{ row }">{{ typeOf(row.key) }}</template>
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
        <el-table-column :label="t('ui.kernel.form_design.column.span')" width="110">
          <template #default="{ row, $index }">
            <el-form-item
              :error="errors.get(`groups[${gi}].fields[${$index}].span`)"
              class="form-layout__cell"
            >
              <el-select v-model="row.span" clearable :disabled="disabled">
                <el-option
                  v-for="n in groupColumns(draft, group)"
                  :key="n"
                  :value="n"
                  :label="t('ui.kernel.form_design.columns_n', { n })"
                />
              </el-select>
            </el-form-item>
          </template>
        </el-table-column>
        <el-table-column :label="t('ui.kernel.form_design.column.default_value')" min-width="200">
          <template #default="{ row, $index }">
            <el-form-item
              :error="errors.get(`groups[${gi}].fields[${$index}].defaultValue`)"
              class="form-layout__cell"
            >
              <DefaultValueInput
                v-if="fieldMap.get(row.key)"
                v-model="row.defaultValue"
                :field="fieldMap.get(row.key)!"
                :disabled="disabled"
              />
            </el-form-item>
          </template>
        </el-table-column>
        <el-table-column
          v-if="!disabled"
          :label="t('common.label.actions')"
          width="250"
          fixed="right"
        >
          <template #default="{ $index }">
            <el-button link :disabled="$index === 0" @click="moveField(group, $index, -1)">
              {{ t('ui.kernel.form_design.move_up') }}
            </el-button>
            <el-button
              link
              :disabled="$index === group.fields.length - 1"
              @click="moveField(group, $index, 1)"
            >
              {{ t('ui.kernel.form_design.move_down') }}
            </el-button>
            <el-dropdown
              v-if="draft.groups.length > 1"
              trigger="click"
              @command="(to: number) => onMoveTo(gi, $index, to)"
            >
              <el-button link type="primary">{{ t('ui.kernel.form_design.move_to') }}</el-button>
              <template #dropdown>
                <el-dropdown-menu>
                  <el-dropdown-item
                    v-for="option in groupOptions.filter((item) => item.index !== gi)"
                    :key="option.index"
                    :command="option.index"
                  >
                    {{ option.label }}
                  </el-dropdown-item>
                </el-dropdown-menu>
              </template>
            </el-dropdown>
            <el-button link type="danger" @click="removeField(group, $index)">
              {{ t('ui.kernel.form_design.unplace') }}
            </el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>
    <el-button v-if="!disabled" :disabled="draft.groups.length >= MAX_GROUPS" @click="onGroupAdd">
      {{ t('ui.kernel.form_design.group_add') }}
    </el-button>
    <el-alert
      v-if="errors.get('groups')"
      type="error"
      :closable="false"
      :title="errors.get('groups')"
    />
    <FormUnplacedFields
      v-if="unplaced.length > 0"
      :keys="unplaced"
      :groups="groupOptions"
      :label-of="labelOf"
      :disabled="disabled"
      @place="(key, to) => addField(draft.groups[to]!, key)"
    />
  </div>
</template>

<style scoped>
.form-layout {
  display: flex;
  flex-direction: column;
  gap: var(--el-spacing-md, 12px);
}

.form-layout__head {
  display: flex;
  gap: var(--el-spacing-md, 12px);
  align-items: flex-start;
}

.form-layout__head :deep(.el-form-item) {
  margin-bottom: 0;
}

.form-layout__title {
  flex: 2;
}

.form-layout__code {
  flex: 1;
}

.form-layout__cols {
  flex: 1;
}

.form-layout__ops {
  display: flex;
  flex: none;
  align-items: center;
  align-self: flex-end;
}

.form-layout__cell {
  margin-bottom: 0;
}

.form-layout__tag {
  margin-left: var(--el-spacing-xs, 4px);
}

.form-layout__alert {
  margin-bottom: var(--el-spacing-sm, 8px);
}
</style>
