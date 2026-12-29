<script setup lang="ts">
// 树形记录页：自引用的基础资料。一次取全部记录，按上级字段组树；搜索时展开命中节点的路径。
// 新增 / 编辑沿用 Schema 表单对话框，「新增下级」预填上级。
import { getFieldValue, type ListSchema, type RecordData } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { fetchListSchema } from '@/platform/api/schemas'
import RecordChangeDrawer from '@/platform/audit/RecordChangeDrawer.vue'
import { fieldLabel } from '@/platform/schema-form/field-text'
import SfTableCell from '@/platform/schema-table/SfTableCell.vue'

import RecordFormDialog from './RecordFormDialog.vue'
import { buildRecordTree, filterRecordTree, type RecordTreeNode } from './record-tree'
import type { RecordPageConfig } from './types'

/** 列表接口单页上限（契约 §7.4） */
const PAGE_SIZE = 200

const props = defineProps<{ config: RecordPageConfig }>()

const { t } = useI18n()
const api = useApi()
const source = computed(() => props.config.source(api))
const textPrefix = computed(() => `ui.${props.config.objectCode}`)
const labelField = computed(() => props.config.labelField ?? 'code')
const parentField = computed(() => props.config.tree?.parentField ?? 'parentId')

const schema = shallowRef<ListSchema | null>(null)
const records = shallowRef<RecordData[]>([])
const loading = ref(false)
const failed = ref(false)
const keyword = ref('')
const dialogOpen = ref(false)
const editingId = ref<string | null>(null)
const initialValues = shallowRef<Record<string, string> | undefined>(undefined)
const initialDisplay = shallowRef<Record<string, string> | undefined>(undefined)
const historyOpen = ref(false)
const historyId = ref<string | null>(null)

const columns = computed(() => {
  const current = schema.value
  if (current === null) {
    return []
  }
  const keys = props.config.tree?.columns ?? current.columns.map((column) => column.key)
  return keys.flatMap((key) => {
    const field = current.fields.find((item) => item.key === key)
    return field ? [{ key, field, label: fieldLabel(t, field) }] : []
  })
})

const texts = (record: RecordData): string[] =>
  columns.value.map((column) => String(getFieldValue(record.values, column.key) ?? ''))
const tree = computed(() => buildRecordTree(records.value, parentField.value))
const rows = computed(() => filterRecordTree(tree.value, keyword.value, texts))
const expandAll = computed(() => keyword.value.trim() !== '')
const asNode = (row: unknown): RecordTreeNode => row as RecordTreeNode

/** 分页取全部记录（单页上限 200） */
async function loadAll(): Promise<RecordData[]> {
  const all: RecordData[] = []
  for (let page = 1; ; page++) {
    const response = await source.value.query({ page, pageSize: PAGE_SIZE })
    all.push(...response.items)
    if (response.items.length === 0 || all.length >= response.total) {
      return all
    }
  }
}

async function load(): Promise<void> {
  loading.value = true
  failed.value = false
  try {
    schema.value ??= await fetchListSchema(api, props.config.objectCode)
    records.value = await loadAll()
  } catch (error) {
    failed.value = true
    notifyError(error, t)
  } finally {
    loading.value = false
  }
}

function openCreate(parent: RecordData | null = null): void {
  editingId.value = null
  initialValues.value = parent ? { [parentField.value]: parent.id } : undefined
  // 引用下拉框要显示上级名称而不是 ID
  initialDisplay.value = parent
    ? { [parentField.value]: String(parent.values[labelField.value] ?? parent.id) }
    : undefined
  dialogOpen.value = true
}

function openEdit(record: RecordData): void {
  editingId.value = record.id
  initialValues.value = undefined
  dialogOpen.value = true
}

function openHistory(record: RecordData): void {
  historyId.value = record.id
  historyOpen.value = true
}

async function remove(record: RecordData): Promise<void> {
  const removeRecord = source.value.remove
  if (removeRecord === undefined) {
    return
  }
  const confirmed = await ElMessageBox.confirm(
    t(`${textPrefix.value}.delete_confirm`, {
      code: String(record.values[labelField.value] ?? ''),
    }),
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
    await removeRecord(record.id)
    ElMessage.success(t('common.message.deleted'))
  } catch (error) {
    // 有子分类 / 被引用不可删，提示后端给的原因
    notifyError(error, t)
  }
  await load()
}

void load()
</script>

<template>
  <el-card role="region" :aria-label="t(`${textPrefix}.title`)">
    <div class="record-tree__toolbar tw:flex tw:gap-ui-sm tw:items-center tw:mb-ui-md">
      <el-input
        v-model="keyword"
        class="record-tree__search"
        clearable
        :placeholder="t(`${textPrefix}.search_placeholder`)"
      />
      <el-button v-permission="`${config.permission}.create`" type="primary" @click="openCreate()">
        {{ t('common.action.create') }}
      </el-button>
    </div>
    <el-result v-if="failed" icon="error" :title="t(`${textPrefix}.load_failed`)">
      <template #extra>
        <el-button type="primary" @click="load">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <el-table
      v-else
      :key="String(expandAll)"
      v-loading="loading"
      :data="rows"
      :row-key="(row: unknown) => asNode(row).record.id"
      :default-expand-all="expandAll"
      :empty-text="t('common.state.empty')"
    >
      <el-table-column
        v-for="column in columns"
        :key="column.key"
        :label="column.label"
        min-width="160"
      >
        <template #default="{ row }">
          <SfTableCell :field="column.field" :row="asNode(row).record" />
        </template>
      </el-table-column>
      <el-table-column :label="t('common.label.actions')" width="300" fixed="right">
        <template #default="{ row }">
          <el-button
            v-permission="`${config.permission}.create`"
            link
            type="primary"
            @click="openCreate(asNode(row).record)"
          >
            {{ t(`${textPrefix}.action.add_child`) }}
          </el-button>
          <el-button
            v-permission="`${config.permission}.update`"
            link
            type="primary"
            @click="openEdit(asNode(row).record)"
          >
            {{ t('common.action.edit') }}
          </el-button>
          <el-button
            v-permission="'kernel.audit.view'"
            link
            type="primary"
            @click="openHistory(asNode(row).record)"
          >
            {{ t('ui.kernel.audit.record_title') }}
          </el-button>
          <el-button
            v-if="source.remove"
            v-permission="`${config.permission}.delete`"
            link
            type="danger"
            @click="remove(asNode(row).record)"
          >
            {{ t('common.action.delete') }}
          </el-button>
        </template>
      </el-table-column>
    </el-table>
    <RecordChangeDrawer
      v-model:open="historyOpen"
      :object-code="config.objectCode"
      :record-id="historyId"
    />
    <RecordFormDialog
      v-model:open="dialogOpen"
      :object-code="config.objectCode"
      :text-prefix="textPrefix"
      :source="source"
      :record-id="editingId"
      :initial-values="initialValues"
      :initial-display="initialDisplay"
      @saved="load"
    />
  </el-card>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.record-tree__search {
  @apply tw:w-[280px];
}
</style>
