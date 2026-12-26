<script setup lang="ts">
import type { ConfigPackageDto } from '@mes/api-client'
import { ElMessage, ElMessageBox } from 'element-plus'
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'
import { errorText } from '@/platform/errors'

import ConfigPackageApplyDialog from './ConfigPackageApplyDialog.vue'
import { formatDateTime, saveJsonFile, sectionLabel } from './config-package-display'

const props = defineProps<{ packageId: string | null }>()
const visible = defineModel<boolean>({ required: true })
const emit = defineEmits<{ changed: [] }>()

const { t, te } = useI18n()
const api = useApi()

const pkg = ref<ConfigPackageDto | null>(null)
const loading = ref(false)
const failed = ref<string | null>(null)
const busy = ref(false)
const applyVisible = ref(false)
const applyVersion = ref<number | null>(null)

/** 请求序号：抽屉切换配置包或关闭后，较早发出的响应不得覆盖当前内容 */
let generation = 0

async function load(): Promise<void> {
  if (!props.packageId) {
    return
  }
  const current = ++generation
  loading.value = true
  failed.value = null
  try {
    const result = await api.tenants.getConfigPackage(props.packageId)
    if (current === generation) {
      pkg.value = result
    }
  } catch (error) {
    if (current === generation) {
      failed.value = errorText(error, t)
    }
  } finally {
    if (current === generation) {
      loading.value = false
    }
  }
}

watch(
  () => [visible.value, props.packageId] as const,
  ([open]) => {
    if (open) {
      pkg.value = null
      void load()
    } else {
      generation++
    }
  },
  { immediate: true },
)

async function run(action: () => Promise<unknown>, doneKey?: string): Promise<void> {
  if (busy.value) {
    return
  }
  busy.value = true
  try {
    await action()
    if (doneKey) {
      ElMessage.success(t(doneKey))
    }
  } catch (error) {
    ElMessage.error(errorText(error, t))
  } finally {
    busy.value = false
  }
}

async function download(version: number): Promise<void> {
  if (!pkg.value) {
    return
  }
  const code = pkg.value.code
  await run(async () => {
    const content = await api.tenants.downloadConfigPackageVersion(pkg.value!.id, version)
    saveJsonFile(`${code}-v${version}.json`, content as never)
  })
}

async function publish(version: number): Promise<void> {
  if (!pkg.value) {
    return
  }
  const id = pkg.value.id
  const current = generation
  await run(async () => {
    const updated = await api.tenants.publishConfigPackage(id, { version })
    // 请求期间抽屉已关闭或切到别的包：只通知列表刷新，不覆盖当前内容
    if (current === generation) {
      pkg.value = updated
    }
    emit('changed')
  }, 'ui.ops.config_package.published_done')
}

async function unpublish(): Promise<void> {
  if (!pkg.value) {
    return
  }
  try {
    await ElMessageBox.confirm(
      t('ui.ops.config_package.confirm_unpublish', { name: pkg.value.name }),
      t('ui.ops.config_package.action.unpublish'),
      { type: 'warning' },
    )
  } catch {
    return
  }
  const id = pkg.value.id
  const current = generation
  await run(async () => {
    const updated = await api.tenants.unpublishConfigPackage(id)
    if (current === generation) {
      pkg.value = updated
    }
    emit('changed')
  }, 'ui.ops.config_package.unpublished_done')
}

function openApply(version: number): void {
  applyVersion.value = version
  applyVisible.value = true
}

async function onApplied(): Promise<void> {
  // 导入记录在详情里，刷新一次；对话框保持打开以显示结果
  await load()
  emit('changed')
}
</script>

<template>
  <el-drawer v-model="visible" :title="t('ui.ops.config_package.detail.title')" size="760px">
    <el-skeleton v-if="loading && !pkg" :rows="4" animated />
    <el-alert v-else-if="failed" type="error" :title="failed" :closable="false" show-icon>
      <el-button class="config-detail__retry" link type="primary" @click="load">
        {{ t('common.action.retry') }}
      </el-button>
    </el-alert>
    <template v-else-if="pkg">
      <el-descriptions :column="2" border>
        <el-descriptions-item :label="t('ui.ops.config_package.field.code')">
          {{ pkg.code }}
        </el-descriptions-item>
        <el-descriptions-item :label="t('ui.ops.config_package.field.name')">
          {{ pkg.name }}
        </el-descriptions-item>
        <el-descriptions-item :label="t('ui.ops.config_package.field.description')" :span="2">
          {{ pkg.description ?? '' }}
        </el-descriptions-item>
        <el-descriptions-item :label="t('ui.ops.config_package.field.template')" :span="2">
          <template v-if="pkg.publishedVersion !== null">
            <el-tag type="success" size="small">
              {{ t('ui.ops.config_package.template_version', { version: pkg.publishedVersion }) }}
            </el-tag>
            <el-button
              class="config-detail__unpublish"
              link
              type="danger"
              :loading="busy"
              @click="unpublish"
            >
              {{ t('ui.ops.config_package.action.unpublish') }}
            </el-button>
          </template>
          <span v-else>{{ t('ui.ops.config_package.not_published') }}</span>
        </el-descriptions-item>
      </el-descriptions>

      <h4>{{ t('ui.ops.config_package.detail.versions') }}</h4>
      <el-table :data="pkg.versions" :empty-text="t('common.state.empty')">
        <el-table-column
          :label="t('ui.ops.config_package.column.version')"
          width="70"
          prop="version"
        />
        <el-table-column :label="t('ui.ops.config_package.column.content')" min-width="200">
          <template #default="{ row }">
            <div v-for="s in row.sections as { code: string; count: number }[]" :key="s.code">
              {{
                t('ui.ops.config_package.section_count', {
                  section: sectionLabel(s.code, t, te),
                  count: s.count,
                })
              }}
            </div>
            <div v-if="row.warningCount > 0" class="config-detail__warning">
              {{ t('ui.ops.config_package.warning_count', { count: row.warningCount }) }}
            </div>
          </template>
        </el-table-column>
        <el-table-column :label="t('ui.ops.config_package.column.source')" min-width="130">
          <template #default="{ row }">
            {{ row.sourceTenantName ?? t('ui.ops.config_package.source_upload') }}
            <div v-if="row.note">{{ row.note }}</div>
          </template>
        </el-table-column>
        <el-table-column :label="t('ui.ops.config_package.column.created_at')" min-width="150">
          <template #default="{ row }">{{ formatDateTime(row.createdAt) }}</template>
        </el-table-column>
        <el-table-column :label="t('common.label.actions')" width="190" fixed="right">
          <template #default="{ row }">
            <el-button
              class="config-detail__download"
              link
              type="primary"
              @click="download(row.version)"
            >
              {{ t('ui.ops.config_package.action.download') }}
            </el-button>
            <el-button
              class="config-detail__apply"
              link
              type="primary"
              @click="openApply(row.version)"
            >
              {{ t('ui.ops.config_package.action.apply') }}
            </el-button>
            <el-button
              v-if="pkg.publishedVersion !== row.version"
              class="config-detail__publish"
              link
              type="primary"
              :loading="busy"
              @click="publish(row.version)"
            >
              {{ t('ui.ops.config_package.action.publish') }}
            </el-button>
          </template>
        </el-table-column>
      </el-table>

      <h4>{{ t('ui.ops.config_package.detail.applications') }}</h4>
      <el-table :data="pkg.applications" :empty-text="t('common.state.empty')">
        <el-table-column :label="t('ui.ops.config_package.column.tenant')" min-width="160">
          <template #default="{ row }">{{ row.tenantName ?? row.tenantId }}</template>
        </el-table-column>
        <el-table-column
          :label="t('ui.ops.config_package.column.version')"
          width="70"
          prop="version"
        />
        <el-table-column :label="t('ui.ops.config_package.column.via')" width="110">
          <template #default="{ row }">{{ t(`ui.ops.config_package.via.${row.via}`) }}</template>
        </el-table-column>
        <el-table-column :label="t('ui.ops.config_package.column.result')" min-width="130">
          <template #default="{ row }">
            {{
              t('ui.ops.config_package.apply.done', { created: row.created, updated: row.updated })
            }}
          </template>
        </el-table-column>
        <el-table-column :label="t('ui.ops.config_package.column.applied_at')" min-width="150">
          <template #default="{ row }">{{ formatDateTime(row.appliedAt) }}</template>
        </el-table-column>
      </el-table>
    </template>

    <ConfigPackageApplyDialog
      v-model="applyVisible"
      :pkg="pkg"
      :version="applyVersion"
      @applied="onApplied"
    />
  </el-drawer>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.config-detail__warning {
  @apply tw:text-warning;
}
</style>
