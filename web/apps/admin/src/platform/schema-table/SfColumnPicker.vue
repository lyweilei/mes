<script setup lang="ts">
import type { ListSchema } from '@mes/shared'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import { fieldLabel } from '@/platform/schema-form/field-text'

import { defaultVisibleKeys, pickableFields } from './table-columns'

/** 列选择器（契约 §5.2）：从 Schema 的全部字段中选择显示的列，可恢复默认 */
const props = defineProps<{ schema: ListSchema }>()
const visible = defineModel<string[]>({ required: true })

const { t } = useI18n()

const fields = computed(() =>
  pickableFields(props.schema).map((field) => ({ key: field.key, label: fieldLabel(t, field) })),
)

/** 至少保留一列 */
const isLast = (key: string) => visible.value.length === 1 && visible.value[0] === key

function restore() {
  visible.value = defaultVisibleKeys(props.schema)
}
</script>

<template>
  <el-popover trigger="click" placement="bottom-end" :width="240">
    <template #reference>
      <el-button class="sf-column-picker__trigger">
        {{ t('ui.kernel.schema_table.action.columns') }}
      </el-button>
    </template>
    <el-checkbox-group v-model="visible" class="sf-column-picker__list">
      <el-checkbox
        v-for="field in fields"
        :key="field.key"
        :value="field.key"
        :label="field.label"
        :disabled="isLast(field.key)"
        :data-column="field.key"
      />
    </el-checkbox-group>
    <el-button link type="primary" class="sf-column-picker__restore" @click="restore">
      {{ t('ui.kernel.schema_table.action.restore_columns') }}
    </el-button>
  </el-popover>
</template>

<style scoped>
.sf-column-picker__list {
  display: flex;
  flex-direction: column;
  max-height: 320px;
  overflow-y: auto;
}
</style>
