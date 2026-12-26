<script setup lang="ts">
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'
import { errorText } from '@/platform/errors'

import { LICENSE_ACCEPT, LICENSE_MAX_BYTES } from './tenant-display'

/** 已上传的营业执照：文件键随新建租户请求提交 */
export interface UploadedLicense {
  key: string
  fileName: string
}

const model = defineModel<UploadedLicense | null>({ required: true })
const error = defineModel<string | undefined>('error')

const { t } = useI18n()
const api = useApi()
const uploading = defineModel<boolean>('uploading', { default: false })

/** 选择文件：先在本地检查类型与大小，通过后立即上传（可选项，失败不影响其他字段） */
async function pick(file: File): Promise<void> {
  error.value = undefined
  if (!LICENSE_ACCEPT.test(file.name)) {
    error.value = t('ui.ops.tenant.create.license_type_invalid')
    return
  }
  if (file.size > LICENSE_MAX_BYTES) {
    error.value = t('ui.ops.tenant.create.license_too_large')
    return
  }
  uploading.value = true
  try {
    const uploaded = await api.tenants.uploadTenantBusinessLicense({
      data: file,
      fileName: file.name,
    })
    model.value = { key: uploaded.key, fileName: uploaded.fileName }
  } catch (failure) {
    model.value = null
    error.value = errorText(failure, t)
  } finally {
    uploading.value = false
  }
}
</script>

<template>
  <div class="tenant-license">
    <el-upload
      :show-file-list="false"
      :auto-upload="false"
      accept=".jpg,.jpeg,.png,.pdf"
      :on-change="(file: { raw?: File }) => file.raw && pick(file.raw)"
    >
      <el-button :loading="uploading">{{ t('ui.ops.tenant.create.license_select') }}</el-button>
    </el-upload>
    <span v-if="model" class="tenant-license__name">
      {{ model.fileName }}
      <el-button link type="primary" @click="model = null">
        {{ t('ui.ops.tenant.create.license_remove') }}
      </el-button>
    </span>
    <span v-else class="tenant-license__hint">{{ t('ui.ops.tenant.create.license_hint') }}</span>
  </div>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.tenant-license {
  @apply tw:flex tw:items-center;
}

.tenant-license__name,
.tenant-license__hint {
  @apply tw:ml-[12px] tw:text-muted;
}
</style>
