<script setup lang="ts">
import { isProblemDetails, type TenantListItemDto } from '@mes/api-client'
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'
import { errorText } from '@/platform/errors'

import { formatDateTime } from './tenant-display'

const props = defineProps<{ tenant: TenantListItemDto | null }>()
const visible = defineModel<boolean>({ required: true })
const emit = defineEmits<{ extended: [] }>()

const { t } = useI18n()
const api = useApi()

const validUntil = ref<Date | null>(null)
const fieldError = ref<string | null>(null)
const notice = ref<string | null>(null)
const submitting = ref(false)

watch(visible, (open) => {
  if (open) {
    validUntil.value = null
    fieldError.value = null
    notice.value = null
  }
})

async function submit(): Promise<void> {
  if (!props.tenant || submitting.value) {
    return
  }
  if (validUntil.value === null) {
    fieldError.value = t('ui.ops.tenant.create.valid_until_required')
    return
  }
  submitting.value = true
  fieldError.value = null
  notice.value = null
  try {
    await api.tenants.extendTenant(props.tenant.id, { validUntil: validUntil.value.toISOString() })
    visible.value = false
    emit('extended')
  } catch (error) {
    const field = isProblemDetails(error)
      ? (error.errors ?? []).find((e) => e.field === 'validUntil')
      : undefined
    if (field && isProblemDetails(error)) {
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
  <el-dialog v-model="visible" :title="t('ui.ops.tenant.extend.title')" width="440px">
    <el-alert
      v-if="notice"
      class="tenant-extend__notice"
      type="error"
      :title="notice"
      :closable="false"
      show-icon
    />
    <p v-if="tenant" class="tenant-extend__current">
      {{
        t('ui.ops.tenant.extend.current', {
          name: tenant.name,
          date: formatDateTime(tenant.validUntil),
        })
      }}
    </p>
    <el-form label-position="top" @submit.prevent>
      <el-form-item :label="t('ui.ops.tenant.extend.new_valid_until')" :error="fieldError ?? ''">
        <el-date-picker v-model="validUntil" class="tenant-extend__valid-until" type="date" />
      </el-form-item>
    </el-form>
    <template #footer>
      <el-button @click="visible = false">{{ t('common.action.cancel') }}</el-button>
      <el-button class="tenant-extend__submit" type="primary" :loading="submitting" @click="submit">
        {{ t('common.action.confirm') }}
      </el-button>
    </template>
  </el-dialog>
</template>

<style scoped>
.tenant-extend__notice {
  margin-bottom: 16px;
}

.tenant-extend__current {
  margin: 0 0 12px;
  color: var(--el-text-color-secondary);
}
</style>
