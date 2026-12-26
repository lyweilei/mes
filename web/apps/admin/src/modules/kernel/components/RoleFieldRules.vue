<script setup lang="ts">
import type { FieldDefinitionDto } from '@mes/api-client'
import { ref, shallowRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'

import { fieldName } from './field-labels'
import { fieldRuleKey, withEntry } from './permission-model'

/**
 * 字段权限：选业务对象，逐字段设「可编辑（默认）/ 只读 / 隐藏」；多角色取最宽松（后端计算）。
 * 必填的预置字段不能设为隐藏，否则创建记录会拿不到值（ADR 0028 已知限制）。
 */
const props = defineProps<{ objectCodes: readonly string[]; disabled?: boolean }>()
const rules = defineModel<Record<string, string>>({ required: true })

const { t, te } = useI18n()
const api = useApi()

const objectCode = ref<string | null>(null)
const fields = shallowRef<FieldDefinitionDto[]>([])
const loading = ref(false)
const failed = ref(false)

const label = (code: string): string => (te(`object.${code}`) ? t(`object.${code}`) : code)
const asField = (row: unknown): FieldDefinitionDto => row as FieldDefinitionDto

/** 只采用最后一次的结果 */
let sequence = 0

async function loadFields(): Promise<void> {
  const code = objectCode.value
  if (!code) {
    fields.value = []
    return
  }
  const current = ++sequence
  loading.value = true
  failed.value = false
  try {
    const list = await api.kernel.listFields(code)
    if (current === sequence) {
      fields.value = list
    }
  } catch (error) {
    if (current === sequence) {
      // 只有可扩展业务对象有字段清单；部门、用户这类对象没有，提示即可
      fields.value = []
      failed.value = true
      notifyError(error, t)
    }
  } finally {
    if (current === sequence) {
      loading.value = false
    }
  }
}

watch(
  () => props.objectCodes,
  (codes) => {
    if (objectCode.value === null || !codes.includes(objectCode.value)) {
      objectCode.value = codes[0] ?? null
    }
  },
  { immediate: true },
)
watch(objectCode, loadFields, { immediate: true })

const access = (field: FieldDefinitionDto): string =>
  rules.value[fieldRuleKey(objectCode.value ?? '', field.key)] ?? ''
function setAccess(field: FieldDefinitionDto, value: string): void {
  rules.value = withEntry(rules.value, fieldRuleKey(objectCode.value ?? '', field.key), value)
}
const canHide = (field: FieldDefinitionDto): boolean =>
  !(field.source === 'system' && field.required)
</script>

<template>
  <div>
    <el-select v-model="objectCode" class="role-fields__object">
      <el-option v-for="code in objectCodes" :key="code" :value="code" :label="label(code)" />
    </el-select>
    <el-empty v-if="failed" :description="t('ui.kernel.role.no_fields')" />
    <el-table v-else v-loading="loading" :data="fields" row-key="key">
      <el-table-column :label="t('ui.kernel.field_manage.column.name')" min-width="200">
        <template #default="{ row }">{{ fieldName(t, asField(row)) }}</template>
      </el-table-column>
      <el-table-column :label="t('ui.kernel.role.field_access')" width="200">
        <template #default="{ row }">
          <el-select
            :model-value="access(asField(row))"
            :disabled="disabled"
            @update:model-value="setAccess(asField(row), $event)"
          >
            <el-option value="" :label="t('ui.kernel.role.field_editable')" />
            <el-option value="readonly" :label="t('enum.kernel.field_access.readonly')" />
            <el-option
              value="hidden"
              :disabled="!canHide(asField(row))"
              :label="t('enum.kernel.field_access.hidden')"
            />
          </el-select>
        </template>
      </el-table-column>
    </el-table>
  </div>
</template>

<style scoped>
@reference '../../../app/styles/index.css';

.role-fields__object {
  @apply tw:w-[260px] tw:mb-ui-md;
}
</style>
