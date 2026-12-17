<script setup lang="ts">
import { isProblemDetails, type AvailableModuleDto } from '@mes/api-client'
import type { FormInstance, FormRules } from 'element-plus'
import { computed, reactive, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'
import { errorText } from '@/platform/errors'

import { CREDIT_CODE_PATTERN, moduleLabel, PHONE_PATTERN, TENANT_KINDS } from './tenant-display'

type Field =
  | 'name'
  | 'creditCode'
  | 'contactName'
  | 'contactPhone'
  | 'adminPhone'
  | 'modules'
  | 'userLimit'
  | 'configPackageCode'
  | 'kind'
  | 'validUntil'

const FIELDS: Field[] = [
  'name',
  'creditCode',
  'contactName',
  'contactPhone',
  'adminPhone',
  'modules',
  'userLimit',
  'configPackageCode',
  'kind',
  'validUntil',
]

const visible = defineModel<boolean>({ required: true })
const emit = defineEmits<{ created: [] }>()

const { t, te } = useI18n()
const api = useApi()

const formRef = ref<FormInstance>()
const modules = ref<AvailableModuleDto[]>([])
const modulesFailed = ref(false)
const submitting = ref(false)
const notice = ref<string | null>(null)

const blank = () => ({
  name: '',
  creditCode: '',
  contactName: '',
  contactPhone: '',
  adminPhone: '',
  modules: [] as string[],
  userLimit: 10,
  configPackageCode: '',
  kind: 'formal',
  validUntil: null as Date | null,
})
const form = reactive(blank())
const fieldErrors = reactive<Partial<Record<Field, string>>>({})

const requiredModules = computed(() => modules.value.filter((m) => m.required).map((m) => m.code))

const rules: FormRules = {
  name: [{ required: true, trigger: 'blur', message: t('ui.ops.tenant.create.name_required') }],
  creditCode: [
    {
      trigger: 'blur',
      validator: (_rule, value: string, callback) =>
        !value.trim() || CREDIT_CODE_PATTERN.test(value.trim())
          ? callback()
          : callback(new Error(t('ui.ops.tenant.create.credit_code_invalid'))),
    },
  ],
  adminPhone: [
    {
      trigger: 'blur',
      validator: (_rule, value: string, callback) =>
        PHONE_PATTERN.test(value.trim())
          ? callback()
          : callback(new Error(t('ui.auth.login.phone_invalid'))),
    },
  ],
  userLimit: [
    {
      trigger: 'change',
      validator: (_rule, value: number | null, callback) =>
        Number.isInteger(value) && (value ?? 0) >= 1
          ? callback()
          : callback(new Error(t('ui.ops.tenant.create.user_limit_invalid'))),
    },
  ],
  validUntil: [
    { required: true, trigger: 'change', message: t('ui.ops.tenant.create.valid_until_required') },
  ],
}

async function loadModules(): Promise<void> {
  modulesFailed.value = false
  try {
    modules.value = await api.tenants.listAvailableModules()
    form.modules = [...requiredModules.value]
  } catch {
    modulesFailed.value = true
  }
}

// 每次打开都是一张空白表单；必选模块默认勾上
watch(visible, (open) => {
  if (!open) {
    return
  }
  Object.assign(form, blank())
  for (const f of FIELDS) {
    fieldErrors[f] = undefined
  }
  notice.value = null
  formRef.value?.clearValidate()
  void loadModules()
})

function onModulesChange(value: unknown): void {
  // 必选模块不可取消
  const selected = new Set(Array.isArray(value) ? (value as string[]) : [])
  for (const code of requiredModules.value) {
    selected.add(code)
  }
  form.modules = [...selected]
}

async function submit(): Promise<void> {
  const valid = await formRef.value?.validate().catch(() => false)
  if (valid === false || submitting.value || form.validUntil === null) {
    return
  }
  submitting.value = true
  notice.value = null
  for (const f of FIELDS) {
    fieldErrors[f] = undefined
  }
  const optional = (value: string) => value.trim() || null
  try {
    await api.tenants.createTenant({
      name: form.name.trim(),
      creditCode: optional(form.creditCode),
      contactName: optional(form.contactName),
      contactPhone: optional(form.contactPhone),
      adminPhone: form.adminPhone.trim(),
      modules: form.modules,
      userLimit: form.userLimit,
      configPackageCode: optional(form.configPackageCode),
      kind: form.kind,
      validFrom: null,
      validUntil: form.validUntil.toISOString(),
    })
    visible.value = false
    emit('created')
  } catch (error) {
    const fieldLevel = isProblemDetails(error)
      ? (error.errors ?? []).filter((e): e is typeof e & { field: Field } =>
          FIELDS.includes((e.field ?? '') as Field),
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
  <el-dialog v-model="visible" :title="t('ui.ops.tenant.create.title')" width="620px">
    <el-alert
      v-if="notice"
      class="tenant-create__notice"
      type="error"
      :title="notice"
      :closable="false"
      show-icon
    />
    <el-form ref="formRef" :model="form" :rules="rules" label-position="top" @submit.prevent>
      <el-form-item prop="name" :label="t('ui.ops.tenant.column.name')" :error="fieldErrors.name">
        <el-input v-model="form.name" class="tenant-create__name" maxlength="100" />
      </el-form-item>
      <el-form-item
        prop="creditCode"
        :label="t('ui.ops.tenant.field.credit_code')"
        :error="fieldErrors.creditCode"
      >
        <el-input v-model="form.creditCode" maxlength="18" />
      </el-form-item>
      <el-row :gutter="16">
        <el-col :span="12">
          <el-form-item
            :label="t('ui.ops.tenant.field.contact_name')"
            :error="fieldErrors.contactName"
          >
            <el-input v-model="form.contactName" maxlength="50" />
          </el-form-item>
        </el-col>
        <el-col :span="12">
          <el-form-item
            :label="t('ui.ops.tenant.field.contact_phone')"
            :error="fieldErrors.contactPhone"
          >
            <el-input v-model="form.contactPhone" maxlength="20" />
          </el-form-item>
        </el-col>
      </el-row>
      <el-form-item
        prop="adminPhone"
        :label="t('ui.ops.tenant.column.admin_phone')"
        :error="fieldErrors.adminPhone"
      >
        <el-input
          v-model="form.adminPhone"
          class="tenant-create__admin-phone"
          maxlength="11"
          inputmode="numeric"
          :placeholder="t('ui.auth.login.phone_placeholder')"
        />
      </el-form-item>
      <el-form-item :label="t('ui.ops.tenant.column.modules')" :error="fieldErrors.modules">
        <el-alert
          v-if="modulesFailed"
          type="warning"
          :title="t('ui.ops.tenant.create.modules_load_failed')"
          :closable="false"
        >
          <el-button link type="primary" @click="loadModules">
            {{ t('common.action.retry') }}
          </el-button>
        </el-alert>
        <el-checkbox-group v-else :model-value="form.modules" @change="onModulesChange">
          <el-checkbox
            v-for="m in modules"
            :key="m.code"
            :value="m.code"
            :disabled="m.required"
            :label="moduleLabel(m.code, t, te)"
          />
        </el-checkbox-group>
      </el-form-item>
      <el-row :gutter="16">
        <el-col :span="12">
          <el-form-item
            prop="userLimit"
            :label="t('ui.ops.tenant.column.user_limit')"
            :error="fieldErrors.userLimit"
          >
            <el-input-number v-model="form.userLimit" :min="1" :step="1" />
          </el-form-item>
        </el-col>
        <el-col :span="12">
          <el-form-item :label="t('ui.ops.tenant.column.kind')" :error="fieldErrors.kind">
            <el-radio-group v-model="form.kind">
              <el-radio v-for="k in TENANT_KINDS" :key="k" :value="k">
                {{ t(`ui.ops.tenant.kind.${k}`) }}
              </el-radio>
            </el-radio-group>
          </el-form-item>
        </el-col>
      </el-row>
      <el-row :gutter="16">
        <el-col :span="12">
          <el-form-item
            prop="validUntil"
            :label="t('ui.ops.tenant.column.valid_until')"
            :error="fieldErrors.validUntil"
          >
            <el-date-picker
              v-model="form.validUntil"
              class="tenant-create__valid-until"
              type="date"
            />
          </el-form-item>
        </el-col>
        <el-col :span="12">
          <el-form-item
            :label="t('ui.ops.tenant.field.config_package')"
            :error="fieldErrors.configPackageCode"
          >
            <el-input v-model="form.configPackageCode" maxlength="50" />
          </el-form-item>
        </el-col>
      </el-row>
    </el-form>
    <template #footer>
      <el-button @click="visible = false">{{ t('common.action.cancel') }}</el-button>
      <el-button class="tenant-create__submit" type="primary" :loading="submitting" @click="submit">
        {{ t('common.action.confirm') }}
      </el-button>
    </template>
  </el-dialog>
</template>

<style scoped>
.tenant-create__notice {
  margin-bottom: 16px;
}
</style>
