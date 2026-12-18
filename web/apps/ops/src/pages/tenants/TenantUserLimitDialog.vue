<script setup lang="ts">
import { isProblemDetails, type TenantDto } from '@mes/api-client'
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'
import { errorText } from '@/platform/errors'

const props = defineProps<{ tenant: TenantDto | null }>()
const visible = defineModel<boolean>({ required: true })
const emit = defineEmits<{ saved: [tenant: TenantDto] }>()

const { t } = useI18n()
const api = useApi()

const userLimit = ref<number | null>(null)
const fieldError = ref<string | null>(null)
const notice = ref<string | null>(null)
const submitting = ref(false)

watch(visible, (open) => {
  if (open) {
    userLimit.value = props.tenant?.userLimit ?? null
    fieldError.value = null
    notice.value = null
  }
})

async function submit(): Promise<void> {
  if (!props.tenant || submitting.value) {
    return
  }
  if (userLimit.value === null || !Number.isInteger(userLimit.value) || userLimit.value < 1) {
    fieldError.value = t('ui.ops.tenant.create.user_limit_invalid')
    return
  }
  submitting.value = true
  fieldError.value = null
  notice.value = null
  try {
    const result = await api.tenants.updateTenantUserLimit(props.tenant.id, {
      userLimit: userLimit.value,
    })
    visible.value = false
    emit('saved', result)
  } catch (error) {
    const field = isProblemDetails(error)
      ? (error.errors ?? []).find((e) => e.field === 'userLimit')
      : undefined
    if (field) {
      fieldError.value = t(field.messageKey, field.args ?? {})
    } else {
      notice.value = errorText(error, t)
    }
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <el-dialog v-model="visible" :title="t('ui.ops.tenant.user_limit.title')" width="440px">
    <el-alert
      v-if="notice"
      class="tenant-user-limit__notice"
      type="error"
      :title="notice"
      :closable="false"
      show-icon
    />
    <p class="tenant-user-limit__hint">{{ t('ui.ops.tenant.user_limit.hint') }}</p>
    <el-form label-position="top" @submit.prevent>
      <el-form-item :label="t('ui.ops.tenant.column.user_limit')" :error="fieldError ?? ''">
        <el-input-number v-model="userLimit" :min="1" :step="1" />
      </el-form-item>
    </el-form>
    <template #footer>
      <el-button @click="visible = false">{{ t('common.action.cancel') }}</el-button>
      <el-button
        class="tenant-user-limit__submit"
        type="primary"
        :loading="submitting"
        @click="submit"
      >
        {{ t('common.action.confirm') }}
      </el-button>
    </template>
  </el-dialog>
</template>

<style scoped>
.tenant-user-limit__notice {
  margin-bottom: 16px;
}

.tenant-user-limit__hint {
  margin: 0 0 12px;
  color: var(--el-text-color-secondary);
}
</style>
