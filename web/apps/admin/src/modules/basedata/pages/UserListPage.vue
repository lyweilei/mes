<script setup lang="ts">
// 用户管理（FE-103，F-B09 / F-A06 / F-O03）：分页列表、按部门 / 状态 / 关键字筛选、新增 / 修改、启用 / 停用，
// 以及启用用户数「已用 / 购买」。用户是带类型的 DTO 接口（ADR 0026 #2），故为手写页。
// 换绑手机号随后端 BE-103；用户不能删除，只能停用（ADR 0026 #3）。
import type { DepartmentDto, UserDto, UserQuotaDto } from '@mes/api-client'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'

import UserFormDialog from '../components/UserFormDialog.vue'
import { buildDepartmentTree } from './department-tree'

const PAGE_SIZE = 20

const { t } = useI18n()
const api = useApi()

const users = shallowRef<UserDto[]>([])
const total = ref(0)
const page = ref(1)
const departments = shallowRef<DepartmentDto[]>([])
const quota = ref<UserQuotaDto | null>(null)
const keyword = ref('')
const departmentId = ref<string | null>(null)
const status = ref<'all' | 'enabled' | 'disabled'>('all')
const loading = ref(false)
const failed = ref(false)
const dialogOpen = ref(false)
const editing = shallowRef<UserDto | null>(null)

const departmentNames = computed(() => new Map(departments.value.map((d) => [d.id, d.name])))
const departmentTree = computed(() => buildDepartmentTree(departments.value))
const quotaText = computed(() =>
  quota.value === null
    ? ''
    : quota.value.limit === null || quota.value.limit === undefined
      ? t('ui.basedata.user.quota_unlimited', { used: quota.value.used })
      : t('ui.basedata.user.quota', { used: quota.value.used, limit: quota.value.limit }),
)
const quotaFull = computed(() => quota.value !== null && !quota.value.canAdd)

const asUser = (row: unknown): UserDto => row as UserDto
const departmentText = (user: UserDto): string =>
  user.departmentIds
    .map((id) => departmentNames.value.get(id) ?? '')
    .filter(Boolean)
    .join('、')

/** 只采用最后一次加载的结果（连续筛选时旧响应可能后到） */
let sequence = 0

async function loadUsers(): Promise<void> {
  const current = ++sequence
  loading.value = true
  failed.value = false
  try {
    const [list, usage] = await Promise.all([
      api.basedata.listUsers(
        keyword.value.trim() || undefined,
        departmentId.value ?? undefined,
        status.value === 'all' ? undefined : status.value === 'enabled',
        page.value,
        PAGE_SIZE,
      ),
      api.basedata.getUserQuota(),
    ])
    if (current === sequence) {
      users.value = list.items
      total.value = list.total
      quota.value = usage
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

async function init(): Promise<void> {
  try {
    departments.value = (await api.basedata.listDepartments()).items
  } catch (error) {
    // 部门只用于筛选与显示名，失败不阻塞用户列表
    notifyError(error, t)
  }
  await loadUsers()
}

function search(): void {
  page.value = 1
  void loadUsers()
}

function changePage(next: number): void {
  page.value = next
  void loadUsers()
}

function openCreate(): void {
  editing.value = null
  dialogOpen.value = true
}

function openEdit(user: UserDto): void {
  editing.value = user
  dialogOpen.value = true
}

/** 启用 / 停用：用当前资料原样提交，只改 isEnabled；重新启用满额时由后端拒绝并提示已用 / 购买 */
async function toggle(user: UserDto): Promise<void> {
  const enabling = !user.isEnabled
  if (!enabling) {
    const confirmed = await ElMessageBox.confirm(
      t('ui.basedata.user.disable_confirm', { name: user.name }),
      {
        type: 'warning',
        confirmButtonText: t('ui.basedata.user.action.disable'),
        cancelButtonText: t('common.action.cancel'),
      },
    ).then(
      () => true,
      () => false,
    )
    if (!confirmed) {
      return
    }
  }
  try {
    await api.basedata.updateUser(user.id, {
      account: user.account,
      phone: user.phone,
      name: user.name,
      departmentIds: user.departmentIds,
      isEnabled: enabling,
      version: user.version,
    })
    ElMessage.success(t('common.message.saved'))
  } catch (error) {
    notifyError(error, t)
  }
  await loadUsers()
}

void init()
</script>

<template>
  <el-card :header="t('ui.basedata.user.title')">
    <div class="user-list__toolbar">
      <el-input
        v-model="keyword"
        class="user-list__search"
        clearable
        :placeholder="t('ui.basedata.user.search_placeholder')"
        @keyup.enter="search"
        @clear="search"
      />
      <el-tree-select
        v-model="departmentId"
        class="user-list__department"
        :data="departmentTree"
        node-key="id"
        :props="{ label: 'name', children: 'children' }"
        check-strictly
        clearable
        default-expand-all
        :placeholder="t('ui.basedata.user.filter_department')"
        @change="search"
      />
      <el-select v-model="status" class="user-list__status" @change="search">
        <el-option value="all" :label="t('ui.basedata.user.status.all')" />
        <el-option value="enabled" :label="t('ui.basedata.user.status.enabled')" />
        <el-option value="disabled" :label="t('ui.basedata.user.status.disabled')" />
      </el-select>
      <el-button @click="search">{{ t('common.action.search') }}</el-button>
      <span class="user-list__spacer" />
      <el-tag v-if="quota" class="user-list__quota" :type="quotaFull ? 'danger' : 'info'">
        {{ quotaText }}
      </el-tag>
      <el-tooltip :disabled="!quotaFull" :content="t('ui.basedata.user.quota_full')">
        <span>
          <el-button
            v-permission="'basedata.user.create'"
            type="primary"
            :disabled="quotaFull"
            @click="openCreate"
          >
            {{ t('common.action.create') }}
          </el-button>
        </span>
      </el-tooltip>
    </div>
    <el-result v-if="failed" icon="error" :title="t('ui.basedata.user.load_failed')">
      <template #extra>
        <el-button type="primary" @click="loadUsers">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <template v-else>
      <el-table
        v-loading="loading"
        :data="users"
        row-key="id"
        :empty-text="t('common.state.empty')"
      >
        <el-table-column :label="t('ui.basedata.user.column.account')" prop="account" width="140" />
        <el-table-column :label="t('ui.basedata.user.column.name')" min-width="140">
          <template #default="{ row }">
            {{ asUser(row).name }}
            <el-tag v-if="asUser(row).isTenantAdmin" size="small" class="user-list__admin">
              {{ t('ui.basedata.user.tenant_admin') }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column :label="t('ui.basedata.user.column.phone')" prop="phone" width="140" />
        <el-table-column :label="t('ui.basedata.user.column.departments')" min-width="180">
          <template #default="{ row }">{{ departmentText(asUser(row)) }}</template>
        </el-table-column>
        <el-table-column :label="t('ui.basedata.user.column.status')" width="90">
          <template #default="{ row }">
            <el-tag :type="row.isEnabled ? 'success' : 'info'" size="small">
              {{
                t(
                  row.isEnabled
                    ? 'ui.basedata.user.status.enabled'
                    : 'ui.basedata.user.status.disabled',
                )
              }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column :label="t('common.label.actions')" width="160" fixed="right">
          <template #default="{ row }">
            <el-button
              v-permission="'basedata.user.update'"
              link
              type="primary"
              @click="openEdit(asUser(row))"
            >
              {{ t('common.action.edit') }}
            </el-button>
            <el-button
              v-if="!asUser(row).isTenantAdmin"
              v-permission="'basedata.user.update'"
              link
              :type="row.isEnabled ? 'danger' : 'primary'"
              @click="toggle(asUser(row))"
            >
              {{
                t(
                  row.isEnabled
                    ? 'ui.basedata.user.action.disable'
                    : 'ui.basedata.user.action.enable',
                )
              }}
            </el-button>
          </template>
        </el-table-column>
      </el-table>
      <el-pagination
        class="user-list__pager"
        layout="total, prev, pager, next"
        :total="total"
        :page-size="PAGE_SIZE"
        :current-page="page"
        @current-change="changePage"
      />
    </template>
    <UserFormDialog
      v-model:open="dialogOpen"
      :departments="departments"
      :user="editing"
      @saved="loadUsers"
    />
  </el-card>
</template>

<style scoped>
.user-list__toolbar {
  display: flex;
  flex-wrap: wrap;
  gap: var(--el-spacing-sm, 8px);
  align-items: center;
  margin-bottom: var(--el-spacing-md, 12px);
}

.user-list__search {
  width: 240px;
}

.user-list__department {
  width: 200px;
}

.user-list__status {
  width: 120px;
}

.user-list__spacer {
  flex: 1;
}

.user-list__admin {
  margin-left: var(--el-spacing-xs, 4px);
}

.user-list__pager {
  justify-content: flex-end;
  margin-top: var(--el-spacing-md, 12px);
}
</style>
