<script setup lang="ts">
// 通用列表页骨架：Schema 加载 + SfTable + 工具栏 / 批量栏 / 行操作 + 变更历史；业务页只给数据源与插槽。
// 文案键（前缀 i18nPrefix）：.title .schema_failed .create .delete_confirm
// .batch.{selected,edit,cancel,delete,limit,partial}
import {
  CirclePlusFilled,
  Clock,
  Delete,
  Document,
  EditPen,
  RefreshLeft,
  Upload,
} from '@element-plus/icons-vue'
import type { ListSchema, RecordData } from '@mes/shared'
import { ElMessage } from 'element-plus'
import { ref, shallowRef, useTemplateRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { fetchListSchema } from '@/platform/api/schemas'
import RecordChangeDrawer from '@/platform/audit/RecordChangeDrawer.vue'
import ImportButton from '@/platform/import-wizard/ImportButton.vue'
import PrintButton from '@/platform/print/PrintButton.vue'

import SfRowActions from './SfRowActions.vue'
import SfTable from './SfTable.vue'
import type { ListQueryFn, TableViews } from './types'
import { useListDelete } from './use-list-delete'

const props = withDefaults(
  defineProps<{
    objectCode: string
    /** 权限前缀，如 basedata.material，按钮权限为 `<前缀>.create / update / delete / view` */
    permission: string
    /** 文案键前缀，见文件头 */
    i18nPrefix: string
    /** 列表 / 导出请求（调用方可在此叠加快捷查询条件） */
    query: ListQueryFn
    exportData?: ListQueryFn
    /** 传给表格自带的视图栏；业务页自带筛选区时不传 */
    views?: TableViews
    /** 加载到 Schema 后的钩子，如恢复快捷查询 */
    onSchema?: (schema: ListSchema) => void
    /** 删除单条记录；不传则不显示删除按钮 */
    removeRecord?: (id: string) => Promise<unknown>
    /** 删除确认文案里的 {code} 取值 */
    recordCode?: (row: RecordData) => string
    /** 批量编辑上限 */
    batchLimit?: number
    importable?: boolean
    /** 禁用「新增」按钮（如用户数已满额） */
    createDisabled?: boolean
    /** 行操作除「编辑」外都收进「操作」菜单 */
    collapseActions?: boolean
    /** 行上是否显示「编辑」/「删除」（如 BOM 只有草稿可改可删）；不给则都显示 */
    rowGuard?: { edit?: (row: RecordData) => boolean; remove?: (row: RecordData) => boolean }
    printable?: boolean
    newDefaultFields?: string[]
  }>(),
  {
    exportData: undefined,
    views: undefined,
    onSchema: undefined,
    removeRecord: undefined,
    recordCode: (row: RecordData) => String(row.values.code ?? ''),
    batchLimit: 1000,
    importable: true,
    createDisabled: false,
    collapseActions: false,
    rowGuard: undefined,
    printable: true,
    newDefaultFields: () => ['createdBy', 'createdAt', 'updatedBy', 'updatedAt'],
  },
)

const emit = defineEmits<{ saved: []; imported: [] }>()

defineSlots<{
  /** 筛选区：透传 SfTable 的 filters 插槽参数，并附带已加载的 schema */
  filters?: (props: Record<string, unknown> & { schema: ListSchema }) => unknown
  toolbar?: () => unknown
  /** 工具栏下方的独立一行（提示、配额等） */
  notice?: () => unknown
  /** 新增 / 编辑表单：业务页渲染自己的抽屉或对话框 */
  form?: (props: {
    recordId: string | null
    open: boolean
    setOpen: (value: boolean) => void
    saved: () => void
  }) => unknown
  batchEdit?: (props: { ids: string[]; close: () => void; saved: () => void }) => unknown
  rowActions?: (props: { row: RecordData; reload: () => Promise<void> | undefined }) => unknown
}>()

const { t } = useI18n()
const api = useApi()
const table = useTemplateRef<InstanceType<typeof SfTable>>('table')

const schema = shallowRef<ListSchema | null>(null)
const schemaFailed = ref(false)
const dialogOpen = ref(false)
const editingId = ref<string | null>(null)
const historyOpen = ref(false)
const historyId = ref<string | null>(null)
const selectedIds = ref<string[]>([])
const batchIds = ref<string[]>([])

const key = (suffix: string) => `${props.i18nPrefix}.${suffix}`
const perm = (action: string) => `${props.permission}.${action}`

async function loadSchema(): Promise<void> {
  schemaFailed.value = false
  try {
    const next = await fetchListSchema(api, props.objectCode)
    props.onSchema?.(next)
    schema.value = next
  } catch (error) {
    schemaFailed.value = true
    notifyError(error, t)
  }
}

function reload(): Promise<void> | undefined {
  return table.value?.reload()
}

function onSaved(): void {
  void reload()
  table.value?.clearSelection()
  emit('saved')
}

function onImported(): void {
  void reload()
  emit('imported')
}

function openCreate(): void {
  editingId.value = null
  dialogOpen.value = true
}

function openEdit(id: string): void {
  editingId.value = id
  dialogOpen.value = true
}

function editSelected(): void {
  const [first] = selectedIds.value
  if (!first) return
  if (selectedIds.value.length === 1) {
    openEdit(first)
    return
  }
  if (selectedIds.value.length > props.batchLimit) {
    ElMessage.warning(t(key('batch.limit')))
    return
  }
  batchIds.value = [...selectedIds.value]
}

function openHistory(row: RecordData): void {
  historyId.value = row.id
  historyOpen.value = true
}

const { deleting, confirmRemove } = useListDelete({
  prefix: props.i18nPrefix,
  selectedIds,
  removeRecord: () => props.removeRecord,
  recordCode: props.recordCode,
  reload,
  clearSelection: () => table.value?.clearSelection(),
})

defineExpose({ reload, clearSelection: () => table.value?.clearSelection() })

void loadSchema()
</script>

<template>
  <el-card class="sf-list-page" shadow="never" role="region" :aria-label="t(key('title'))">
    <el-result v-if="schemaFailed" icon="error" :title="t(key('schema_failed'))">
      <template #extra>
        <el-button type="primary" @click="loadSchema">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <SfTable
      v-else-if="schema"
      ref="table"
      :schema="schema"
      :query="query"
      :export-data="exportData"
      :views="views"
      selectable
      enhanced
      :new-default-fields="newDefaultFields"
      @selection-change="selectedIds = $event"
    >
      <template v-if="$slots.filters" #filters="filters">
        <slot name="filters" v-bind="filters" :schema="schema" />
      </template>
      <template #toolbar>
        <el-button
          v-permission="perm('create')"
          :icon="CirclePlusFilled"
          type="primary"
          :disabled="createDisabled"
          @click="openCreate"
          >{{ t(key('create')) }}</el-button
        >
        <slot name="toolbar" />
      </template>
      <template v-if="$slots.notice" #afterToolbar><slot name="notice" /></template>
      <template v-if="importable" #afterExport>
        <ImportButton
          v-permission="perm('create')"
          show-icon
          :object-code="objectCode"
          @imported="onImported"
        />
      </template>
      <template #toolbarEnd>
        <el-button
          v-if="importable"
          v-permission="'kernel.audit.view'"
          text
          :icon="Document"
          @click="$router.push({ path: '/kernel/audit', query: { objectCode, action: 'import' } })"
        >
          {{ t('ui.kernel.schema_table.action.import_log') }}
        </el-button>
        <el-button
          v-permission="'kernel.audit.view'"
          text
          :icon="Clock"
          @click="$router.push({ path: '/kernel/audit', query: { objectCode } })"
        >
          {{ t('ui.kernel.schema_table.action.audit_log') }}
        </el-button>
      </template>
      <template v-if="selectedIds.length" #selection="{ canExport, exportSelected }">
        <span class="sf-list-batch-count">{{
          t(key('batch.selected'), { count: selectedIds.length })
        }}</span>
        <el-button v-if="canExport" :icon="Upload" @click="exportSelected">{{
          t('common.action.export')
        }}</el-button>
        <PrintButton
          v-if="printable"
          v-permission="perm('view')"
          compact
          :object-code="objectCode"
          :ids="selectedIds"
          @queued="table?.clearSelection()"
        />
        <el-button
          v-if="$slots.batchEdit"
          v-permission="perm('update')"
          :icon="EditPen"
          :disabled="deleting"
          @click="editSelected"
          >{{ t(key('batch.edit')) }}</el-button
        >
        <el-button
          v-if="removeRecord"
          v-permission="perm('delete')"
          :icon="Delete"
          class="sf-list-batch-delete"
          :loading="deleting"
          @click="confirmRemove()"
          >{{ t('common.action.delete') }}</el-button
        >
        <span class="sf-list-batch-cancel"
          ><el-button :icon="RefreshLeft" :disabled="deleting" @click="table?.clearSelection()">{{
            t(key('batch.cancel'))
          }}</el-button></span
        >
      </template>
      <template #rowActions="{ row }">
        <el-button
          v-if="rowGuard?.edit?.(row) ?? true"
          v-permission="perm('update')"
          link
          type="primary"
          @click="openEdit(row.id)"
        >
          {{ t('common.action.edit') }}
        </el-button>
        <SfRowActions :collapsed="collapseActions">
          <slot name="rowActions" :row="row" :reload="reload" />
          <el-button
            v-permission="'kernel.audit.view'"
            link
            type="primary"
            @click="openHistory(row)"
          >
            {{ t('ui.kernel.audit.record_title') }}
          </el-button>
          <el-button
            v-if="removeRecord && (rowGuard?.remove?.(row) ?? true)"
            v-permission="perm('delete')"
            link
            type="danger"
            @click="confirmRemove(row)"
          >
            {{ t('common.action.delete') }}
          </el-button>
        </SfRowActions>
      </template>
    </SfTable>
    <div v-else v-loading="true" class="tw:min-h-[200px]" />
    <RecordChangeDrawer
      v-model:open="historyOpen"
      hide-create
      :object-code="objectCode"
      :record-id="historyId"
    />
    <slot
      v-if="batchIds.length"
      name="batchEdit"
      :ids="batchIds"
      :close="() => (batchIds = [])"
      :saved="onSaved"
    />
    <slot
      name="form"
      :record-id="editingId"
      :open="dialogOpen"
      :set-open="(value: boolean) => (dialogOpen = value)"
      :saved="onSaved"
    />
  </el-card>
</template>

<style scoped src="./SfListPage.css"></style>
