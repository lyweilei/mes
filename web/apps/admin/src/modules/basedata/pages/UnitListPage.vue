<script setup lang="ts">
// 计量单位（FE-110，F-B01）：平铺列表 + 新增 / 修改 / 删除。单位是带类型的 DTO 而非 Schema 记录（ADR 0048 #1），手写页面。
import type { UnitDto } from '@mes/api-client'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import RecordChangeDrawer from '@/platform/audit/RecordChangeDrawer.vue'

import UnitFormDialog from '../components/UnitFormDialog.vue'

const { t } = useI18n()
const api = useApi()

const units = shallowRef<UnitDto[]>([])
const loading = ref(false)
const failed = ref(false)
const keyword = ref('')
const dialogOpen = ref(false)
const editing = shallowRef<UnitDto | null>(null)
const historyOpen = ref(false)
const historyId = ref<string | null>(null)

const rows = computed(() => {
  const needle = keyword.value.trim().toLowerCase()
  return needle === ''
    ? units.value
    : units.value.filter(
        (u) => u.code.toLowerCase().includes(needle) || u.name.toLowerCase().includes(needle),
      )
})

const asUnit = (row: unknown): UnitDto => row as UnitDto

async function load(): Promise<void> {
  loading.value = true
  failed.value = false
  try {
    units.value = (await api.basedata.listUnits()).items
  } catch (error) {
    failed.value = true
    notifyError(error, t)
  } finally {
    loading.value = false
  }
}

function openEdit(unit: UnitDto | null): void {
  editing.value = unit
  dialogOpen.value = true
}

function openHistory(unit: UnitDto): void {
  historyId.value = unit.id
  historyOpen.value = true
}

async function remove(unit: UnitDto): Promise<void> {
  const confirmed = await ElMessageBox.confirm(
    t('ui.basedata.unit.delete_confirm', { name: unit.name }),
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
    await api.basedata.deleteUnit(unit.id)
    ElMessage.success(t('common.message.deleted'))
  } catch (error) {
    // 被物料使用不可删，提示后端给的原因
    notifyError(error, t)
  }
  await load()
}

void load()
</script>

<template>
  <el-card :header="t('ui.basedata.unit.title')">
    <div class="unit-list__toolbar">
      <el-input
        v-model="keyword"
        class="unit-list__search"
        clearable
        :placeholder="t('ui.basedata.unit.search_placeholder')"
      />
      <el-button v-permission="'basedata.unit.create'" type="primary" @click="openEdit(null)">
        {{ t('common.action.create') }}
      </el-button>
    </div>
    <el-result v-if="failed" icon="error" :title="t('ui.basedata.unit.load_failed')">
      <template #extra>
        <el-button type="primary" @click="load">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <el-table
      v-else
      v-loading="loading"
      :data="rows"
      row-key="id"
      :empty-text="t('common.state.empty')"
    >
      <el-table-column :label="t('ui.basedata.unit.column.code')" prop="code" width="160" />
      <el-table-column :label="t('ui.basedata.unit.column.name')" prop="name" min-width="160" />
      <el-table-column :label="t('ui.basedata.unit.column.scale')" prop="scale" width="100" />
      <el-table-column :label="t('ui.basedata.unit.column.rounding')" width="140">
        <template #default="{ row }">{{ t(`enum.kernel.rounding.${row.rounding}`) }}</template>
      </el-table-column>
      <el-table-column :label="t('ui.basedata.unit.column.status')" width="90">
        <template #default="{ row }">
          <el-tag :type="row.isEnabled ? 'success' : 'info'" size="small">
            {{
              t(
                row.isEnabled
                  ? 'ui.basedata.unit.status.enabled'
                  : 'ui.basedata.unit.status.disabled',
              )
            }}
          </el-tag>
        </template>
      </el-table-column>
      <el-table-column :label="t('common.label.actions')" width="220" fixed="right">
        <template #default="{ row }">
          <el-button
            v-permission="'basedata.unit.update'"
            link
            type="primary"
            @click="openEdit(asUnit(row))"
          >
            {{ t('common.action.edit') }}
          </el-button>
          <el-button
            v-permission="'kernel.audit.view'"
            link
            type="primary"
            @click="openHistory(asUnit(row))"
          >
            {{ t('ui.kernel.audit.record_title') }}
          </el-button>
          <el-button
            v-permission="'basedata.unit.delete'"
            link
            type="danger"
            @click="remove(asUnit(row))"
          >
            {{ t('common.action.delete') }}
          </el-button>
        </template>
      </el-table-column>
    </el-table>
    <RecordChangeDrawer
      v-model:open="historyOpen"
      object-code="basedata.unit"
      :record-id="historyId"
    />
    <UnitFormDialog v-model:open="dialogOpen" :unit="editing" @saved="load" />
  </el-card>
</template>

<style scoped>
.unit-list__toolbar {
  display: flex;
  gap: var(--el-spacing-sm, 8px);
  align-items: center;
  margin-bottom: var(--el-spacing-md, 12px);
}

.unit-list__search {
  width: 280px;
}
</style>
