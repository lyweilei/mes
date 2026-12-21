<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import TenantLicenseUpload, { type UploadedLicense } from './TenantLicenseUpload.vue'

defineProps<{
  errors: Partial<Record<'factoryCode' | 'factoryName' | 'businessLicenseKey', string>>
}>()

const code = defineModel<string>('code', { required: true })
const name = defineModel<string>('name', { required: true })
const license = defineModel<UploadedLicense | null>('license', { required: true })
const uploading = defineModel<boolean>('uploading', { default: false })

const { t } = useI18n()
const uploadError = ref<string>()
const licenseError = computed(() => uploadError.value)
</script>

<template>
  <el-row :gutter="16">
    <el-col :span="12">
      <el-form-item
        prop="factoryCode"
        :label="t('ui.ops.tenant.column.factory_code')"
        :error="errors.factoryCode"
      >
        <el-input
          v-model="code"
          class="tenant-create__factory-code"
          maxlength="32"
          :placeholder="t('ui.ops.tenant.create.factory_code_hint')"
        />
      </el-form-item>
    </el-col>
    <el-col :span="12">
      <el-form-item
        prop="factoryName"
        :label="t('ui.ops.tenant.column.factory_name')"
        :error="errors.factoryName"
      >
        <el-input v-model="name" class="tenant-create__factory-name" maxlength="100" />
      </el-form-item>
    </el-col>
  </el-row>
  <el-form-item
    :label="t('ui.ops.tenant.field.business_license')"
    :error="licenseError ?? errors.businessLicenseKey"
  >
    <tenant-license-upload
      v-model="license"
      v-model:uploading="uploading"
      v-model:error="uploadError"
    />
  </el-form-item>
</template>
