<script setup lang="ts">
import { isProblemDetails } from '@mes/api-client'
import type { FormInstance, FormRules } from 'element-plus'
import { reactive, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'
import { errorText } from '@/platform/errors'

import { OPERATOR_ROLES, PHONE_PATTERN } from './account-display'

type Field = 'phone' | 'name' | 'role'

const visible = defineModel<boolean>({ required: true })
const emit = defineEmits<{ created: [] }>()

const { t } = useI18n()
const api = useApi()

const formRef = ref<FormInstance>()
const form = reactive({ phone: '', name: '', role: 'operator' })
const fieldErrors = reactive<Partial<Record<Field, string>>>({})
const notice = ref<string | null>(null)
const submitting = ref(false)

const rules: FormRules = {
  phone: [
    {
      trigger: 'blur',
      validator: (_rule, value: string, callback) =>
        PHONE_PATTERN.test(value.trim())
          ? callback()
          : callback(new Error(t('ui.auth.login.phone_invalid'))),
    },
  ],
  name: [{ required: true, trigger: 'blur', message: t('ui.ops.account.create.name_required') }],
}

// 每次打开都是一张空白表单
watch(visible, (open) => {
  if (open) {
    Object.assign(form, { phone: '', name: '', role: 'operator' })
    Object.assign(fieldErrors, { phone: undefined, name: undefined, role: undefined })
    notice.value = null
    formRef.value?.clearValidate()
  }
})

async function submit(): Promise<void> {
  const valid = await formRef.value?.validate().catch(() => false)
  if (valid === false || submitting.value) {
    return
  }
  submitting.value = true
  notice.value = null
  try {
    await api.accounts.createOperatorAccount({
      phone: form.phone.trim(),
      name: form.name.trim(),
      role: form.role,
    })
    visible.value = false
    emit('created')
  } catch (error) {
    const fieldLevel = isProblemDetails(error)
      ? (error.errors ?? []).filter((e): e is typeof e & { field: Field } =>
          ['phone', 'name', 'role'].includes(e.field ?? ''),
        )
      : []
    for (const e of fieldLevel) {
      fieldErrors[e.field] = t(e.messageKey, e.args ?? {})
    }
    notice.value = fieldLevel.length > 0 ? null : errorText(error, t)
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <el-dialog v-model="visible" :title="t('ui.ops.account.create.title')" width="440px">
    <el-alert
      v-if="notice"
      class="account-create__notice"
      type="error"
      :title="notice"
      :closable="false"
      show-icon
    />
    <el-form ref="formRef" :model="form" :rules="rules" label-position="top" @submit.prevent>
      <el-form-item prop="phone" :label="t('ui.auth.login.phone')" :error="fieldErrors.phone">
        <el-input
          v-model="form.phone"
          class="account-create__phone"
          maxlength="11"
          inputmode="numeric"
          :placeholder="t('ui.auth.login.phone_placeholder')"
        />
      </el-form-item>
      <el-form-item prop="name" :label="t('ui.ops.account.column.name')" :error="fieldErrors.name">
        <el-input
          v-model="form.name"
          class="account-create__name"
          maxlength="50"
          :placeholder="t('common.placeholder.input')"
        />
      </el-form-item>
      <el-form-item prop="role" :label="t('ui.ops.account.column.role')" :error="fieldErrors.role">
        <el-radio-group v-model="form.role">
          <el-radio v-for="role in OPERATOR_ROLES" :key="role" :value="role">
            {{ t(`ui.ops.account.role.${role}`) }}
          </el-radio>
        </el-radio-group>
      </el-form-item>
    </el-form>
    <template #footer>
      <el-button @click="visible = false">{{ t('common.action.cancel') }}</el-button>
      <el-button
        class="account-create__submit"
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
@reference '../../app/styles/index.css';

.account-create__notice {
  @apply tw:mb-[16px];
}
</style>
