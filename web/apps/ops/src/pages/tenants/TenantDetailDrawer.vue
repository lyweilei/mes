<script setup lang="ts">
import type { TenantDto } from '@mes/api-client'
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'
import { errorText } from '@/platform/errors'

import TenantModulesDialog from './TenantModulesDialog.vue'
import TenantUserLimitDialog from './TenantUserLimitDialog.vue'
import { formatDateTime, moduleLabel, stepModuleCode } from './tenant-display'

const props = defineProps<{ tenantId: string | null }>()
const visible = defineModel<boolean>({ required: true })
const emit = defineEmits<{ changed: [] }>()

const { t, te } = useI18n()
const api = useApi()

const tenant = ref<TenantDto | null>(null)
const loading = ref(false)
const failed = ref<string | null>(null)
const retrying = ref(false)
const modulesOpen = ref(false)
const userLimitOpen = ref(false)

/** 请求序号：抽屉切换租户或关闭后，较早发出的响应不得覆盖当前内容 */
let generation = 0

async function load(): Promise<void> {
  if (!props.tenantId) {
    return
  }
  const current = ++generation
  loading.value = true
  failed.value = null
  try {
    const result = await api.tenants.getTenant(props.tenantId)
    if (current === generation) {
      tenant.value = result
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
  () => [visible.value, props.tenantId] as const,
  ([open]) => {
    if (open) {
      tenant.value = null
      retrying.value = false
      void load()
    } else {
      generation++
    }
  },
  { immediate: true },
)

async function retry(): Promise<void> {
  if (!tenant.value || retrying.value) {
    return
  }
  const current = generation
  const id = tenant.value.id
  retrying.value = true
  try {
    const result = await api.tenants.retryTenantProvision(id)
    emit('changed')
    if (current === generation) {
      tenant.value = result
    }
  } catch (error) {
    if (current === generation) {
      failed.value = errorText(error, t)
    }
  } finally {
    if (current === generation) {
      retrying.value = false
    }
  }
}

/** 模块 / 用户数保存后：以返回的租户记录刷新抽屉，并通知列表刷新 */
function onSaved(result: TenantDto): void {
  // 保存期间抽屉可能已切到别的租户：只有仍是同一租户时才覆盖抽屉内容
  if (tenant.value?.id === result.id) {
    tenant.value = result
  }
  emit('changed')
}

const licenseOpening = ref(false)

async function openLicense(): Promise<void> {
  if (!props.tenantId || licenseOpening.value) {
    return
  }
  licenseOpening.value = true
  try {
    const link = await api.tenants.getTenantBusinessLicense(props.tenantId)
    window.open(link.url, '_blank', 'noopener')
  } catch (error) {
    failed.value = errorText(error, t)
  } finally {
    licenseOpening.value = false
  }
}

function stepLabel(key: string): string {
  const code = stepModuleCode(key)
  return code
    ? t('ui.ops.tenant.step.module', { module: moduleLabel(code, t, te) })
    : t('ui.ops.tenant.step.config_package')
}

function stepType(status: string): 'success' | 'danger' | 'primary' | 'info' {
  switch (status) {
    case 'succeeded':
      return 'success'
    case 'failed':
      return 'danger'
    case 'running':
      return 'primary'
    default:
      return 'info'
  }
}
</script>

<template>
  <el-drawer v-model="visible" :title="t('ui.ops.tenant.detail.title')" size="520px">
    <div v-loading="loading" class="tenant-detail">
      <el-alert v-if="failed" type="error" :title="failed" :closable="false" show-icon />
      <template v-if="tenant">
        <el-descriptions :column="1" border>
          <el-descriptions-item :label="t('ui.ops.tenant.column.name')">
            {{ tenant.name }}
          </el-descriptions-item>
          <el-descriptions-item :label="t('ui.ops.tenant.column.factory_code')">
            {{ tenant.factoryCode }}
          </el-descriptions-item>
          <el-descriptions-item :label="t('ui.ops.tenant.column.factory_name')">
            {{ tenant.factoryName }}
          </el-descriptions-item>
          <el-descriptions-item :label="t('ui.ops.tenant.field.business_license')">
            <template v-if="tenant.businessLicenseName">
              <el-button
                class="tenant-detail__license"
                link
                type="primary"
                :loading="licenseOpening"
                @click="openLicense"
              >
                {{ tenant.businessLicenseName }}
              </el-button>
            </template>
            <template v-else>-</template>
          </el-descriptions-item>
          <el-descriptions-item :label="t('ui.ops.tenant.field.credit_code')">
            {{ tenant.creditCode ?? '-' }}
          </el-descriptions-item>
          <el-descriptions-item :label="t('ui.ops.tenant.field.contact_name')">
            {{ tenant.contactName ?? '-' }}
          </el-descriptions-item>
          <el-descriptions-item :label="t('ui.ops.tenant.field.contact_phone')">
            {{ tenant.contactPhone ?? '-' }}
          </el-descriptions-item>
          <el-descriptions-item :label="t('ui.ops.tenant.column.admin_phone')">
            {{ tenant.adminPhone }}
          </el-descriptions-item>
          <el-descriptions-item :label="t('ui.ops.tenant.column.kind')">
            {{ t(`ui.ops.tenant.kind.${tenant.kind}`) }}
          </el-descriptions-item>
          <el-descriptions-item :label="t('ui.ops.tenant.column.user_limit')">
            {{ tenant.userLimit }}
            <el-button
              class="tenant-detail__set-user-limit"
              link
              type="primary"
              @click="userLimitOpen = true"
            >
              {{ t('ui.ops.tenant.action.set_user_limit') }}
            </el-button>
          </el-descriptions-item>
          <el-descriptions-item :label="t('ui.ops.tenant.column.modules')">
            {{ tenant.modules.map((m) => moduleLabel(m, t, te)).join('、') }}
            <el-button
              class="tenant-detail__set-modules"
              link
              type="primary"
              :disabled="tenant.provisionStatus !== 'succeeded'"
              @click="modulesOpen = true"
            >
              {{ t('ui.ops.tenant.action.set_modules') }}
            </el-button>
          </el-descriptions-item>
          <el-descriptions-item :label="t('ui.ops.tenant.field.config_package')">
            {{ tenant.configPackageCode ?? '-' }}
          </el-descriptions-item>
          <el-descriptions-item :label="t('ui.ops.tenant.field.valid_from')">
            {{ formatDateTime(tenant.validFrom) }}
          </el-descriptions-item>
          <el-descriptions-item :label="t('ui.ops.tenant.column.valid_until')">
            {{ formatDateTime(tenant.validUntil) }}
          </el-descriptions-item>
          <el-descriptions-item :label="t('ui.ops.tenant.field.grace_ends_at')">
            {{ formatDateTime(tenant.graceEndsAt) }}
          </el-descriptions-item>
          <el-descriptions-item v-if="tenant.disabledAt" :label="t('ui.ops.tenant.field.disabled')">
            {{ formatDateTime(tenant.disabledAt) }}
            <template v-if="tenant.disabledReason">
              {{ t(`ui.ops.tenant.disabled_reason.${tenant.disabledReason}`) }}
            </template>
          </el-descriptions-item>
        </el-descriptions>

        <h4 class="tenant-detail__section">{{ t('ui.ops.tenant.detail.provision') }}</h4>
        <el-alert
          v-if="tenant.provisionError"
          class="tenant-detail__error"
          type="error"
          :title="tenant.provisionError"
          :closable="false"
        />
        <el-timeline>
          <el-timeline-item
            v-for="step in tenant.steps"
            :key="step.key"
            :type="stepType(step.status)"
          >
            {{
              t('ui.ops.tenant.step.line', {
                step: stepLabel(step.key),
                status: t(`ui.ops.tenant.provision.${step.status}`),
              })
            }}
            <div v-if="step.error" class="tenant-detail__step-error">{{ step.error }}</div>
          </el-timeline-item>
        </el-timeline>
        <el-button
          v-if="tenant.provisionStatus !== 'succeeded'"
          class="tenant-detail__retry"
          type="primary"
          :loading="retrying"
          @click="retry"
        >
          {{ t('ui.ops.tenant.action.retry_provision') }}
        </el-button>
      </template>
    </div>
    <TenantModulesDialog v-model="modulesOpen" :tenant="tenant" @saved="onSaved" />
    <TenantUserLimitDialog v-model="userLimitOpen" :tenant="tenant" @saved="onSaved" />
  </el-drawer>
</template>

<style scoped>
.tenant-detail__section {
  margin: 20px 0 8px;
}

.tenant-detail__error {
  margin-bottom: 12px;
}

.tenant-detail__step-error {
  color: var(--el-color-danger);
  font-size: var(--el-font-size-small);
}
</style>
