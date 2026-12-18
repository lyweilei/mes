<script setup lang="ts">
// 租户数据导出（FE-405，F-O06）：先向本人手机号发验证码（二次验证），再带验证码申请全量导出；
// 导出是后台任务，进度与下载在任务中心（ADR 0090）。到期提醒是后端发的站内消息，由消息中心展示。
import { ElMessage } from 'element-plus'
import { onBeforeUnmount, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { useJobStore } from '@/platform/jobs/job.store'

const { t } = useI18n()
const api = useApi()
const jobs = useJobStore()

const code = ref('')
const sending = ref(false)
const submitting = ref(false)
const sent = ref(false)
const expiresMinutes = ref(5)
const countdown = ref(0)
let timer: ReturnType<typeof setInterval> | undefined

function startCountdown(seconds: number): void {
  countdown.value = seconds
  clearInterval(timer)
  timer = setInterval(() => {
    countdown.value -= 1
    if (countdown.value <= 0) {
      clearInterval(timer)
    }
  }, 1000)
}

onBeforeUnmount(() => clearInterval(timer))

async function sendCode(): Promise<void> {
  sending.value = true
  try {
    const result = await api.kernel.sendTenantExportCode()
    sent.value = true
    expiresMinutes.value = Math.max(1, Math.round(result.expiresInSeconds / 60))
    startCountdown(result.resendAfterSeconds)
  } catch (error) {
    notifyError(error, t)
  } finally {
    sending.value = false
  }
}

async function submit(): Promise<void> {
  submitting.value = true
  try {
    await api.kernel.requestTenantExport({ code: code.value.trim() })
    code.value = ''
    sent.value = false
    ElMessage.success(t('ui.kernel.tenant_export.submitted'))
    // 让任务中心立即出现新任务
    await jobs.reload(api.kernel).catch(() => undefined)
  } catch (error) {
    notifyError(error, t)
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <el-card :header="t('ui.kernel.tenant_export.title')" class="tenant-export">
    <p>{{ t('ui.kernel.tenant_export.intro') }}</p>
    <el-alert :title="t('ui.kernel.tenant_export.notice')" type="warning" :closable="false" />

    <h4>{{ t('ui.kernel.tenant_export.step_code') }}</h4>
    <el-button
      data-action="send-code"
      :loading="sending"
      :disabled="countdown > 0"
      @click="sendCode()"
    >
      {{
        countdown > 0
          ? t('ui.kernel.tenant_export.resend', { seconds: countdown })
          : t('ui.kernel.tenant_export.send_code')
      }}
    </el-button>
    <span v-if="sent" class="tenant-export__hint" data-field="sent">
      {{ t('ui.kernel.tenant_export.code_sent', { minutes: expiresMinutes }) }}
    </span>

    <h4>{{ t('ui.kernel.tenant_export.step_request') }}</h4>
    <el-input
      v-model="code"
      class="tenant-export__code"
      maxlength="8"
      :placeholder="t('ui.kernel.tenant_export.code_placeholder')"
    />
    <el-button
      type="primary"
      data-action="submit"
      :loading="submitting"
      :disabled="!sent || code.trim().length === 0"
      @click="submit()"
    >
      {{ t('ui.kernel.tenant_export.submit') }}
    </el-button>
  </el-card>
</template>

<style scoped>
.tenant-export__code {
  width: 220px;
  margin-right: 12px;
}

.tenant-export__hint {
  margin-left: 12px;
  color: var(--el-text-color-secondary);
}
</style>
