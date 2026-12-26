<script setup lang="ts">
import type { ListView } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { notifyError } from '@/platform/api/errors'
import { usePermissionStore } from '@/platform/permission/permission.store'

import type { SavedView, TableViews, ViewSnapshot } from './types'

/** 公共视图的新增 / 修改 / 删除所需权限（ADR 0035 #4）；个人视图任何登录用户可存 */
const PUBLISH_PERMISSION = 'kernel.listview.publish'

/**
 * 视图选择与保存（F-K03）：默认视图 / 公共视图 / 个人视图切换；「保存」覆盖当前视图，「另存为」新建个人或公共视图，
 * 「删除」当前视图。保存的内容来自 `snapshot()`（列、筛选、排序）；筛选条件有误时返回 `null` 不保存。
 */
const props = defineProps<{
  views: TableViews
  snapshot: () => ViewSnapshot | null
}>()
const emit = defineEmits<{ apply: [view: SavedView | null] }>()

const { t } = useI18n()
const permissions = usePermissionStore()

const list = shallowRef<SavedView[]>([])
const currentId = ref('')
const dialogOpen = ref(false)
const name = ref('')
const scope = ref<ListView['scope']>('personal')
const saving = ref(false)

const current = computed(() => list.value.find((v) => v.id === currentId.value) ?? null)
const publicViews = computed(() => list.value.filter((v) => v.scope === 'public'))
const personalViews = computed(() => list.value.filter((v) => v.scope === 'personal'))
const canPublish = computed(() => permissions.can(PUBLISH_PERMISSION))

async function load(): Promise<void> {
  try {
    list.value = await props.views.list()
  } catch (error) {
    notifyError(error, t)
  }
}

function select(id: string): void {
  currentId.value = id
  emit('apply', current.value)
}

async function run(action: () => Promise<void>): Promise<void> {
  saving.value = true
  try {
    await action()
  } catch (error) {
    notifyError(error, t)
    await load()
  } finally {
    saving.value = false
  }
}

function overwrite(): Promise<void> | void {
  const view = current.value
  const snapshot = props.snapshot()
  if (!view || !snapshot) {
    return
  }
  return run(async () => {
    const saved = await props.views.overwrite(view, snapshot)
    ElMessage.success(t('common.message.saved'))
    await load()
    currentId.value = saved.id
  })
}

function openSaveAs(): void {
  name.value = ''
  scope.value = 'personal'
  dialogOpen.value = true
}

function saveAs(): Promise<void> | void {
  const snapshot = props.snapshot()
  const trimmed = name.value.trim()
  if (!snapshot || trimmed === '') {
    return
  }
  return run(async () => {
    const saved = await props.views.create(trimmed, scope.value, snapshot)
    ElMessage.success(t('common.message.saved'))
    dialogOpen.value = false
    await load()
    currentId.value = saved.id
  })
}

async function remove(): Promise<void> {
  const view = current.value
  if (!view) {
    return
  }
  const confirmed = await ElMessageBox.confirm(
    t('ui.kernel.schema_table.view.delete_confirm', { name: view.name }),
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
  await run(async () => {
    await props.views.remove(view)
    ElMessage.success(t('common.message.deleted'))
    await load()
    select('')
  })
}

void load()
</script>

<template>
  <div class="sf-view-bar">
    <el-select
      :model-value="currentId"
      class="sf-view-bar__select"
      :aria-label="t('ui.kernel.schema_table.view.label')"
      @update:model-value="select"
    >
      <el-option value="" :label="t('ui.kernel.schema_table.view.default')" />
      <el-option-group
        v-if="publicViews.length > 0"
        :label="t('ui.kernel.schema_table.view.public')"
      >
        <el-option v-for="v in publicViews" :key="v.id" :value="v.id" :label="v.name" />
      </el-option-group>
      <el-option-group
        v-if="personalViews.length > 0"
        :label="t('ui.kernel.schema_table.view.personal')"
      >
        <el-option v-for="v in personalViews" :key="v.id" :value="v.id" :label="v.name" />
      </el-option-group>
    </el-select>
    <el-button
      v-if="current?.editable"
      :loading="saving"
      data-action="overwrite"
      @click="overwrite"
    >
      {{ t('common.action.save') }}
    </el-button>
    <el-button data-action="save-as" @click="openSaveAs">
      {{ t('ui.kernel.schema_table.view.save_as') }}
    </el-button>
    <el-button v-if="current?.editable" type="danger" plain data-action="remove" @click="remove">
      {{ t('common.action.delete') }}
    </el-button>
    <el-dialog v-model="dialogOpen" :title="t('ui.kernel.schema_table.view.save_as')" width="420px">
      <el-form label-width="80px" @submit.prevent>
        <el-form-item :label="t('ui.kernel.schema_table.view.name')" required>
          <el-input v-model="name" maxlength="50" />
        </el-form-item>
        <el-form-item :label="t('ui.kernel.schema_table.view.scope')">
          <el-radio-group v-model="scope">
            <el-radio value="personal">{{ t('ui.kernel.schema_table.view.personal') }}</el-radio>
            <el-radio value="public" :disabled="!canPublish">
              {{ t('ui.kernel.schema_table.view.public') }}
            </el-radio>
          </el-radio-group>
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="dialogOpen = false">{{ t('common.action.cancel') }}</el-button>
        <el-button type="primary" :loading="saving" data-action="confirm-save-as" @click="saveAs">
          {{ t('common.action.save') }}
        </el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.sf-view-bar {
  @apply tw:flex tw:gap-ui-sm tw:items-center;
}

.sf-view-bar__select {
  @apply tw:w-[200px];
}
</style>
