<script setup lang="ts">
// 物料分类（FE-110，F-B02）：树形列表 + 新增下级 / 修改 / 删除。分类是带类型的 DTO（ADR 0048 #1），手写页面。
import type { MaterialCategoryDto } from '@mes/api-client'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import RecordChangeDrawer from '@/platform/audit/RecordChangeDrawer.vue'

import MaterialCategoryFormDialog from '../components/MaterialCategoryFormDialog.vue'
import { buildCategoryTree, filterCategoryTree, type CategoryNode } from './category-tree'

const { t } = useI18n()
const api = useApi()

const categories = shallowRef<MaterialCategoryDto[]>([])
const loading = ref(false)
const failed = ref(false)
const keyword = ref('')
const dialogOpen = ref(false)
const editing = shallowRef<MaterialCategoryDto | null>(null)
const defaultParentId = ref<string | null>(null)
const historyOpen = ref(false)
const historyId = ref<string | null>(null)

const tree = computed(() => buildCategoryTree(categories.value))
const rows = computed(() => filterCategoryTree(tree.value, keyword.value))
const expandAll = computed(() => keyword.value.trim() !== '')
const asCategory = (row: unknown): CategoryNode => row as CategoryNode

async function load(): Promise<void> {
  loading.value = true
  failed.value = false
  try {
    categories.value = (await api.basedata.listMaterialCategories()).items
  } catch (error) {
    failed.value = true
    notifyError(error, t)
  } finally {
    loading.value = false
  }
}

function openCreate(parent: MaterialCategoryDto | null = null): void {
  editing.value = null
  defaultParentId.value = parent?.id ?? null
  dialogOpen.value = true
}

function openEdit(row: MaterialCategoryDto): void {
  editing.value = row
  dialogOpen.value = true
}

function openHistory(row: MaterialCategoryDto): void {
  historyId.value = row.id
  historyOpen.value = true
}

async function remove(row: MaterialCategoryDto): Promise<void> {
  const confirmed = await ElMessageBox.confirm(
    t('ui.basedata.category.delete_confirm', { name: row.name }),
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
    await api.basedata.deleteMaterialCategory(row.id)
    ElMessage.success(t('common.message.deleted'))
  } catch (error) {
    // 有子分类 / 有物料不可删，提示后端给的原因
    notifyError(error, t)
  }
  await load()
}

void load()
</script>

<template>
  <el-card :header="t('ui.basedata.category.title')">
    <div class="category-list__toolbar">
      <el-input
        v-model="keyword"
        class="category-list__search"
        clearable
        :placeholder="t('ui.basedata.category.search_placeholder')"
      />
      <el-button
        v-permission="'basedata.material_category.create'"
        type="primary"
        @click="openCreate()"
      >
        {{ t('common.action.create') }}
      </el-button>
    </div>
    <el-result v-if="failed" icon="error" :title="t('ui.basedata.category.load_failed')">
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
      <el-table-column :label="t('ui.basedata.category.column.name')" prop="name" min-width="220" />
      <el-table-column :label="t('ui.basedata.category.column.code')" prop="code" width="180" />
      <el-table-column
        :label="t('ui.basedata.category.column.code_segment')"
        prop="codeSegment"
        width="160"
      />
      <el-table-column :label="t('common.label.actions')" width="300" fixed="right">
        <template #default="{ row }">
          <el-button
            v-permission="'basedata.material_category.create'"
            link
            type="primary"
            @click="openCreate(asCategory(row))"
          >
            {{ t('ui.basedata.category.action.add_child') }}
          </el-button>
          <el-button
            v-permission="'basedata.material_category.update'"
            link
            type="primary"
            @click="openEdit(asCategory(row))"
          >
            {{ t('common.action.edit') }}
          </el-button>
          <el-button
            v-permission="'kernel.audit.view'"
            link
            type="primary"
            @click="openHistory(asCategory(row))"
          >
            {{ t('ui.kernel.audit.record_title') }}
          </el-button>
          <el-button
            v-permission="'basedata.material_category.delete'"
            link
            type="danger"
            @click="remove(asCategory(row))"
          >
            {{ t('common.action.delete') }}
          </el-button>
        </template>
      </el-table-column>
    </el-table>
    <RecordChangeDrawer
      v-model:open="historyOpen"
      object-code="basedata.material_category"
      :record-id="historyId"
    />
    <MaterialCategoryFormDialog
      v-model:open="dialogOpen"
      :categories="categories"
      :category="editing"
      :default-parent-id="defaultParentId"
      @saved="load"
    />
  </el-card>
</template>

<style scoped>
.category-list__toolbar {
  display: flex;
  gap: var(--el-spacing-sm, 8px);
  align-items: center;
  margin-bottom: var(--el-spacing-md, 12px);
}

.category-list__search {
  width: 280px;
}
</style>
