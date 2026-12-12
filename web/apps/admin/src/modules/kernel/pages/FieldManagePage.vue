<script setup lang="ts">
// 字段管理 MVP（FE-008，F-K01）：选业务对象 → 列出预置 + 自定义字段 → 新增 / 修改 / 删除自定义字段。
// 字段变更即时生效：列表与表单的 Schema 每次打开页面都向后端重新获取（ADR 0009 #11）。
// 正式页面 key `kernel.field.list`（菜单路由 /kernel/field，权限 kernel.field.manage，后端 KernelMenus 声明）；FE-108 补全引用 / 附件类型。
import type { BusinessObjectDto, FieldDefinitionDto } from '@mes/api-client'
import { ElMessage, ElMessageBox } from 'element-plus'
import { ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'

import FieldEditDialog from '../components/FieldEditDialog.vue'
import { fieldName, fieldSourceLabelKey, fieldTypeLabelKey } from '../components/field-labels'

const { t, te } = useI18n()
const api = useApi()

const objects = shallowRef<BusinessObjectDto[]>([])
const objectCode = ref<string | null>(null)
const fields = shallowRef<FieldDefinitionDto[]>([])
const loading = ref(false)
const failed = ref(false)
const dialogOpen = ref(false)
const editing = shallowRef<FieldDefinitionDto | null>(null)

/** 只采用最后一次加载的结果（快速切换对象时旧响应可能后到） */
let sequence = 0

async function loadFields(): Promise<void> {
  const code = objectCode.value
  if (code === null) {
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
      failed.value = true
      notifyError(error, t)
    }
  } finally {
    if (current === sequence) {
      loading.value = false
    }
  }
}

async function load(): Promise<void> {
  if (objects.value.length === 0) {
    failed.value = false
    try {
      objects.value = await api.kernel.listBusinessObjects()
    } catch (error) {
      failed.value = true
      notifyError(error, t)
      return
    }
    objectCode.value = objects.value[0]?.code ?? null
  }
  await loadFields()
}

/** 对象显示名：资源键 `object.<对象代码>`，没有则显示代码 */
const objectLabel = (code: string): string => (te(`object.${code}`) ? t(`object.${code}`) : code)

/** el-table 的插槽行不带类型，取回本表的行类型 */
const asField = (row: unknown): FieldDefinitionDto => row as FieldDefinitionDto

const yesNo = (value: boolean | undefined): string =>
  t(value ? 'common.value.yes' : 'common.value.no')

function openCreate(): void {
  editing.value = null
  dialogOpen.value = true
}

function openEdit(field: FieldDefinitionDto): void {
  editing.value = field
  dialogOpen.value = true
}

async function remove(field: FieldDefinitionDto): Promise<void> {
  const code = objectCode.value
  if (code === null) {
    return
  }
  const confirmed = await ElMessageBox.confirm(
    t('ui.kernel.field_manage.delete_confirm', { name: fieldName(t, field) }),
    {
      type: 'warning',
      confirmButtonText: t('common.action.delete'),
      cancelButtonText: t('common.action.cancel'),
    },
  ).then(
    () => true,
    () => false,
  )
  if (!confirmed) {
    return
  }
  try {
    await api.kernel.deleteCustomField(code, field.key)
    ElMessage.success(t('common.message.deleted'))
  } catch (error) {
    notifyError(error, t)
  }
  await loadFields()
}

void load()
</script>

<template>
  <el-card :header="t('ui.kernel.field_manage.title')">
    <div class="field-manage__toolbar">
      <span>{{ t('ui.kernel.field_manage.object') }}</span>
      <el-select v-model="objectCode" class="field-manage__object" @change="loadFields">
        <el-option
          v-for="item in objects"
          :key="item.code"
          :value="item.code"
          :label="objectLabel(item.code)"
        />
      </el-select>
      <el-button type="primary" :disabled="objectCode === null" @click="openCreate">
        {{ t('ui.kernel.field_manage.action.create') }}
      </el-button>
    </div>
    <el-result v-if="failed" icon="error" :title="t('ui.kernel.field_manage.load_failed')">
      <template #extra>
        <el-button type="primary" @click="load">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <el-table v-else v-loading="loading" :data="fields" row-key="key" class="field-manage__table">
      <el-table-column :label="t('ui.kernel.field_manage.column.name')" min-width="160">
        <template #default="{ row }">{{ fieldName(t, asField(row)) }}</template>
      </el-table-column>
      <el-table-column prop="key" :label="t('ui.kernel.field_manage.column.key')" min-width="160" />
      <el-table-column :label="t('ui.kernel.field_manage.column.type')" width="110">
        <template #default="{ row }">{{ t(fieldTypeLabelKey(row.type)) }}</template>
      </el-table-column>
      <el-table-column :label="t('ui.kernel.field_manage.column.source')" width="90">
        <template #default="{ row }">
          <el-tag :type="row.source === 'custom' ? 'primary' : 'info'" size="small">
            {{ t(fieldSourceLabelKey(row.source)) }}
          </el-tag>
        </template>
      </el-table-column>
      <el-table-column :label="t('ui.kernel.field_manage.column.required')" width="80">
        <template #default="{ row }">{{ yesNo(row.required) }}</template>
      </el-table-column>
      <el-table-column :label="t('ui.kernel.field_manage.column.filterable')" width="90">
        <template #default="{ row }">{{ yesNo(row.filterable) }}</template>
      </el-table-column>
      <el-table-column :label="t('ui.kernel.field_manage.column.list_visible')" width="90">
        <template #default="{ row }">{{ yesNo(row.listVisible) }}</template>
      </el-table-column>
      <el-table-column :label="t('ui.kernel.field_manage.column.exportable')" width="90">
        <template #default="{ row }">{{ yesNo(row.exportable) }}</template>
      </el-table-column>
      <el-table-column :label="t('common.label.actions')" width="130" fixed="right">
        <template #default="{ row }">
          <template v-if="row.source === 'custom'">
            <el-button link type="primary" @click="openEdit(asField(row))">
              {{ t('common.action.edit') }}
            </el-button>
            <el-button link type="danger" @click="remove(asField(row))">
              {{ t('common.action.delete') }}
            </el-button>
          </template>
        </template>
      </el-table-column>
    </el-table>
    <FieldEditDialog
      v-if="objectCode"
      v-model:open="dialogOpen"
      :object-code="objectCode"
      :field="editing"
      @saved="loadFields"
    />
  </el-card>
</template>

<style scoped>
.field-manage__toolbar {
  display: flex;
  gap: var(--el-spacing-sm, 8px);
  align-items: center;
  margin-bottom: var(--el-spacing-md, 12px);
}

.field-manage__object {
  width: 240px;
}
</style>
