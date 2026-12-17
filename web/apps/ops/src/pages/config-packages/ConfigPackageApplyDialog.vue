<script setup lang="ts">
import type {
  ConfigApplyDto,
  ConfigDiffDto,
  ConfigPackageDto,
  TenantListItemDto,
} from '@mes/api-client'
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'
import { errorText } from '@/platform/errors'

import { diffTagType, sectionLabel, warningText } from './config-package-display'

/** 导入：选目标租户 → 差异预览 → 带预览摘要确认导入 → 显示结果与提示 */
const props = defineProps<{ pkg: ConfigPackageDto | null; version: number | null }>()
const visible = defineModel<boolean>({ required: true })
const emit = defineEmits<{ applied: [] }>()

const { t, te } = useI18n()
const api = useApi()

const tenants = ref<TenantListItemDto[]>([])
const tenantId = ref('')
const tenantLoading = ref(false)
const diff = ref<ConfigDiffDto | null>(null)
const result = ref<ConfigApplyDto | null>(null)
const previewing = ref(false)
const applying = ref(false)
const notice = ref<string | null>(null)
/** 预览请求序号：切换目标租户后，较早发出的预览不得覆盖当前内容 */
let generation = 0

watch(visible, (open) => {
  generation++
  if (open) {
    tenantId.value = ''
    diff.value = null
    result.value = null
    notice.value = null
    void searchTenants('')
  }
})

watch(tenantId, () => {
  generation++
  diff.value = null
  notice.value = null
})

async function searchTenants(keyword: string): Promise<void> {
  tenantLoading.value = true
  try {
    tenants.value = (
      await api.tenants.listTenants(keyword.trim() || undefined, undefined, 1, 20)
    ).items
  } catch (error) {
    notice.value = errorText(error, t)
  } finally {
    tenantLoading.value = false
  }
}

async function preview(): Promise<void> {
  if (!props.pkg || props.version === null || !tenantId.value || previewing.value) {
    return
  }
  const current = ++generation
  previewing.value = true
  notice.value = null
  try {
    const value = await api.tenants.diffConfigPackage(props.pkg.id, props.version, {
      tenantId: tenantId.value,
    })
    if (current === generation) {
      diff.value = value
    }
  } catch (error) {
    if (current === generation) {
      notice.value = errorText(error, t)
    }
  } finally {
    previewing.value = false
  }
}

async function apply(): Promise<void> {
  if (!props.pkg || props.version === null || !diff.value || applying.value) {
    return
  }
  applying.value = true
  notice.value = null
  const current = generation
  try {
    const applied = await api.tenants.applyConfigPackage(props.pkg.id, props.version, {
      tenantId: tenantId.value,
      digest: diff.value.digest,
    })
    // 请求期间对话框已关闭 / 重开：导入已完成，只通知刷新，不改动新会话的界面
    if (current === generation) {
      result.value = applied
    }
    emit('applied')
  } catch (error) {
    if (current === generation) {
      // 预览之后目标或包变了（diff_stale）：作废旧预览，要求重新预览
      diff.value = null
      notice.value = errorText(error, t)
    }
  } finally {
    applying.value = false
  }
}
</script>

<template>
  <el-dialog
    v-model="visible"
    :title="
      t('ui.ops.config_package.apply.title', { name: pkg?.name ?? '', version: version ?? 0 })
    "
    width="760px"
  >
    <el-alert
      v-if="notice"
      class="config-apply__notice"
      type="error"
      :title="notice"
      :closable="false"
      show-icon
    />

    <template v-if="result">
      <el-alert
        class="config-apply__done"
        type="success"
        :closable="false"
        show-icon
        :title="
          t('ui.ops.config_package.apply.done', {
            created: result.created,
            updated: result.updated,
          })
        "
      />
      <template v-for="section in result.sections" :key="section.code">
        <p
          v-for="w in section.warnings"
          :key="`${section.code}/${w.key}/${w.messageKey}`"
          class="config-apply__warning"
        >
          {{
            t('ui.ops.config_package.apply.warning_line', {
              section: sectionLabel(section.code, t, te),
              key: w.key,
              text: warningText(w.messageKey, t, te),
            })
          }}
        </p>
      </template>
    </template>

    <template v-else>
      <div class="config-apply__target">
        <el-select
          v-model="tenantId"
          class="config-apply__tenant"
          filterable
          remote
          :remote-method="searchTenants"
          :loading="tenantLoading"
          :placeholder="t('ui.ops.config_package.apply.target')"
        >
          <el-option v-for="item in tenants" :key="item.id" :label="item.name" :value="item.id" />
        </el-select>
        <el-button
          class="config-apply__preview"
          type="primary"
          :disabled="!tenantId"
          :loading="previewing"
          @click="preview"
        >
          {{ t('ui.ops.config_package.apply.preview') }}
        </el-button>
      </div>

      <template v-if="diff">
        <p class="config-apply__summary">
          {{
            t('ui.ops.config_package.apply.summary', {
              added: diff.added,
              changed: diff.changed,
              unchanged: diff.unchanged,
            })
          }}
        </p>
        <p class="config-apply__hint">{{ t('ui.ops.config_package.apply.hint') }}</p>
        <el-collapse>
          <el-collapse-item
            v-for="section in diff.sections"
            :key="section.code"
            :name="section.code"
          >
            <template #title>
              {{ sectionLabel(section.code, t, te) }}
              <span class="config-apply__counts">
                {{
                  t('ui.ops.config_package.apply.section_counts', {
                    added: section.added,
                    changed: section.changed,
                    unchanged: section.unchanged,
                  })
                }}
              </span>
            </template>
            <el-table :data="section.items" size="small" :empty-text="t('common.state.empty')">
              <el-table-column
                :label="t('ui.ops.config_package.column.item')"
                min-width="200"
                prop="label"
              />
              <el-table-column :label="t('ui.ops.config_package.column.status')" width="110">
                <template #default="{ row }">
                  <el-tag :type="diffTagType(row.status)" size="small">
                    {{ t(`ui.ops.config_package.diff.${row.status}`) }}
                  </el-tag>
                </template>
              </el-table-column>
              <el-table-column :label="t('ui.ops.config_package.column.warnings')" min-width="240">
                <template #default="{ row }">
                  <div v-for="w in row.warnings as string[]" :key="w" class="config-apply__warning">
                    {{ warningText(w, t, te) }}
                  </div>
                </template>
              </el-table-column>
            </el-table>
          </el-collapse-item>
        </el-collapse>
      </template>
    </template>

    <template #footer>
      <el-button @click="visible = false">
        {{ result ? t('common.action.close') : t('common.action.cancel') }}
      </el-button>
      <el-button
        v-if="!result"
        class="config-apply__confirm"
        type="primary"
        :disabled="!diff"
        :loading="applying"
        @click="apply"
      >
        {{ t('ui.ops.config_package.apply.confirm') }}
      </el-button>
    </template>
  </el-dialog>
</template>

<style scoped>
.config-apply__notice,
.config-apply__done {
  margin-bottom: 16px;
}

.config-apply__target {
  display: flex;
  gap: 12px;
}

.config-apply__tenant {
  flex: 1;
}

.config-apply__summary {
  margin: 16px 0 4px;
  font-weight: 600;
}

.config-apply__hint {
  margin: 0 0 12px;
  color: var(--el-text-color-secondary);
}

.config-apply__counts {
  margin-left: 12px;
  color: var(--el-text-color-secondary);
}

.config-apply__warning {
  color: var(--el-color-warning);
}
</style>
