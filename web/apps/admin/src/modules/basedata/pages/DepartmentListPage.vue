<script setup lang="ts">
// 部门管理（FE-102，F-B07）：树形列表 + 新增 / 修改 / 删除。部门用带类型的 DTO 接口而非 Schema 记录
// （ADR 0025 #1：上级与负责人是引用字段，树形展示也不是平铺 Schema 表格），所以这里是手写页面。
import type { DepartmentDto, UserDto } from '@mes/api-client'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import RecordChangeDrawer from '@/platform/audit/RecordChangeDrawer.vue'

import DepartmentFormDialog from '../components/DepartmentFormDialog.vue'
import { buildDepartmentTree, filterDepartmentTree, type DepartmentNode } from './department-tree'

const { t } = useI18n()
const api = useApi()

const departments = shallowRef<DepartmentDto[]>([])
const leaders = shallowRef<ReadonlyMap<string, UserDto>>(new Map())
const loading = ref(false)
const failed = ref(false)
const keyword = ref('')
const dialogOpen = ref(false)
const historyOpen = ref(false)
const historyId = ref<string | null>(null)
const editing = shallowRef<DepartmentDto | null>(null)
const defaultParentId = ref<string | null>(null)

const tree = computed(() => buildDepartmentTree(departments.value))
const rows = computed(() => filterDepartmentTree(tree.value, keyword.value))
/** 有搜索词时展开全部，便于看到命中项 */
const expandAll = computed(() => keyword.value.trim() !== '')

const asDepartment = (row: unknown): DepartmentNode => row as DepartmentNode

/** 负责人只存了 ID，逐个取名称；取不到（已不在数据范围内等）的显示为空 */
async function loadLeaders(items: readonly DepartmentDto[]): Promise<void> {
  const ids = [...new Set(items.flatMap((d) => (d.leaderUserId ? [d.leaderUserId] : [])))]
  const found = await Promise.allSettled(ids.map((id) => api.basedata.getUser(id)))
  leaders.value = new Map(
    found.flatMap((r) => (r.status === 'fulfilled' ? [[r.value.id, r.value] as const] : [])),
  )
}

async function load(): Promise<void> {
  loading.value = true
  failed.value = false
  try {
    const { items } = await api.basedata.listDepartments()
    departments.value = items
    await loadLeaders(items)
  } catch (error) {
    failed.value = true
    notifyError(error, t)
  } finally {
    loading.value = false
  }
}

function leaderName(row: DepartmentDto): string {
  return row.leaderUserId ? (leaders.value.get(row.leaderUserId)?.name ?? '') : ''
}

function openCreate(parent: DepartmentDto | null = null): void {
  editing.value = null
  defaultParentId.value = parent?.id ?? null
  dialogOpen.value = true
}

function openHistory(row: DepartmentDto): void {
  historyId.value = row.id
  historyOpen.value = true
}

function openEdit(row: DepartmentDto): void {
  editing.value = row
  dialogOpen.value = true
}

async function remove(row: DepartmentDto): Promise<void> {
  const confirmed = await ElMessageBox.confirm(
    t('ui.basedata.department.delete_confirm', { name: row.name }),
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
    await api.basedata.deleteDepartment(row.id)
    ElMessage.success(t('common.message.deleted'))
  } catch (error) {
    // 有下级 / 有用户不可删等业务拒绝，提示后端给的原因
    notifyError(error, t)
  }
  await load()
}

void load()
</script>

<template>
  <el-card :header="t('ui.basedata.department.title')">
    <div class="department-list__toolbar">
      <el-input
        v-model="keyword"
        class="department-list__search"
        clearable
        :placeholder="t('ui.basedata.department.search_placeholder')"
      />
      <el-button v-permission="'basedata.department.create'" type="primary" @click="openCreate()">
        {{ t('common.action.create') }}
      </el-button>
    </div>
    <el-result v-if="failed" icon="error" :title="t('ui.basedata.department.load_failed')">
      <template #extra>
        <el-button type="primary" @click="load">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <el-table
      v-else
      :key="String(expandAll)"
      v-loading="loading"
      :data="rows"
      row-key="id"
      :default-expand-all="expandAll"
      :empty-text="t('common.state.empty')"
    >
      <el-table-column
        :label="t('ui.basedata.department.column.name')"
        prop="name"
        min-width="220"
      />
      <el-table-column :label="t('ui.basedata.department.column.code')" prop="code" width="160" />
      <el-table-column :label="t('ui.basedata.department.column.leader')" min-width="140">
        <template #default="{ row }">{{ leaderName(asDepartment(row)) }}</template>
      </el-table-column>
      <el-table-column :label="t('ui.basedata.department.column.status')" width="90">
        <template #default="{ row }">
          <el-tag :type="row.isEnabled ? 'success' : 'info'" size="small">
            {{
              t(
                row.isEnabled
                  ? 'ui.basedata.department.status.enabled'
                  : 'ui.basedata.department.status.disabled',
              )
            }}
          </el-tag>
        </template>
      </el-table-column>
      <el-table-column :label="t('common.label.actions')" width="290" fixed="right">
        <template #default="{ row }">
          <el-button
            v-permission="'basedata.department.create'"
            link
            type="primary"
            @click="openCreate(asDepartment(row))"
          >
            {{ t('ui.basedata.department.action.add_child') }}
          </el-button>
          <el-button
            v-permission="'basedata.department.update'"
            link
            type="primary"
            @click="openEdit(asDepartment(row))"
          >
            {{ t('common.action.edit') }}
          </el-button>
          <el-button
            v-permission="'kernel.audit.view'"
            link
            type="primary"
            @click="openHistory(asDepartment(row))"
          >
            {{ t('ui.kernel.audit.record_title') }}
          </el-button>
          <el-button
            v-permission="'basedata.department.delete'"
            link
            type="danger"
            @click="remove(asDepartment(row))"
          >
            {{ t('common.action.delete') }}
          </el-button>
        </template>
      </el-table-column>
    </el-table>
    <RecordChangeDrawer
      v-model:open="historyOpen"
      object-code="basedata.department"
      :record-id="historyId"
    />
    <DepartmentFormDialog
      v-model:open="dialogOpen"
      :departments="departments"
      :department="editing"
      :default-parent-id="defaultParentId"
      :leaders="leaders"
      @saved="load"
    />
  </el-card>
</template>

<style scoped>
.department-list__toolbar {
  display: flex;
  gap: var(--el-spacing-sm, 8px);
  align-items: center;
  margin-bottom: var(--el-spacing-md, 12px);
}

.department-list__search {
  width: 280px;
}
</style>
