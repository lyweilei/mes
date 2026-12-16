<script setup lang="ts">
// 图片选择（FE-301）：读成 data URI 内嵌版面，只收 PNG / JPEG 且不超过 200 KB（ADR 0069 #5）。
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'

import { imageBytes, MAX_IMAGE_BYTES } from './layout-model'

const model = defineModel<string | null | undefined>({ required: true })
const { t } = useI18n()

function onImageSelected(event: Event): void {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  input.value = ''
  if (!file) {
    return
  }
  if (!['image/png', 'image/jpeg'].includes(file.type)) {
    ElMessage.error(t('ui.kernel.print_design.image_type'))
    return
  }
  if (file.size > MAX_IMAGE_BYTES) {
    ElMessage.error(t('ui.kernel.print_design.image_too_large', { max: MAX_IMAGE_BYTES / 1024 }))
    return
  }
  const reader = new FileReader()
  reader.onload = () => {
    if (typeof reader.result === 'string' && imageBytes(reader.result) !== null) {
      model.value = reader.result
    }
  }
  reader.readAsDataURL(file)
}
</script>

<template>
  <div class="pd-image">
    <input
      type="file"
      accept="image/png,image/jpeg"
      data-test="image-input"
      @change="onImageSelected"
    />
    <div class="pd-image__hint">
      {{ t('ui.kernel.print_design.image_hint', { max: MAX_IMAGE_BYTES / 1024 }) }}
    </div>
  </div>
</template>

<style scoped>
.pd-image__hint {
  font-size: var(--el-font-size-extra-small);
  line-height: 1.5;
  color: var(--el-text-color-secondary);
}
</style>
