<script setup lang="ts">
// 图片的组件配置（FE-322）：来源（上传 / 地址 / 字段）、透明度、保持比例。
// 上传走内核附件服务；地址由后端拉取（只允许 http / https）；字段只列图片类字段，多图模式下附件字段也可选。
import type { PrintElementV2, PrintFieldsDto } from '@mes/api-client'
import { ElMessage } from 'element-plus'
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'
import { checkFile, uploadAttachment } from '@/platform/attachments/attachment-upload'

import FieldPickerDialog from './FieldPickerDialog.vue'
import { buildFieldTree, findField, imageFieldAccept } from './field-tree'
import { printFieldName } from './print-fields'

const props = defineProps<{
  element: PrintElementV2
  fields: PrintFieldsDto
  /** 多图模式：字段可选附件类型，序号失效 */
  multiImage: boolean
  errors: ReadonlyMap<string, string>
  path: string
}>()
const emit = defineEmits<{ patch: [changes: Partial<PrintElementV2>] }>()

/** 打印模板图片所属的附件对象（后端在 BaseData 模块声明） */
const ATTACHMENT_OBJECT = 'kernel.print_template'
const IMAGE_TYPES = ['.png', '.jpg', '.jpeg', '.svg']
const MAX_IMAGE_MB = 2

const { t } = useI18n()
const api = useApi()
const picking = ref(false)
const uploading = ref(false)
const fileName = ref('')

const source = computed(() => props.element.source ?? 'upload')
const error = (key: string): string | undefined => props.errors.get(`${props.path}.${key}`)
const nodes = computed(() =>
  buildFieldTree(t, props.fields, { scope: 'main', accept: imageFieldAccept(props.multiImage) }),
)
const fieldLabel = computed(() => {
  const key = props.element.field
  const field = key ? findField(props.fields, key) : undefined
  return field ? printFieldName(t, field) : (key ?? '')
})

/** 换来源时清掉别的来源的设置，免得后端按「来源与设置不符」拒绝 */
const setSource = (value: string): void =>
  emit('patch', { source: value, attachmentId: null, url: null, field: null, index: null })

async function upload(options: { file: File }): Promise<void> {
  const problem = checkFile(options.file, { accept: IMAGE_TYPES, maxSizeMb: MAX_IMAGE_MB })
  if (problem) {
    ElMessage.error(t(problem.messageKey, problem.args as Record<string, string | number>))
    return
  }
  uploading.value = true
  try {
    const attachment = await uploadAttachment(api, ATTACHMENT_OBJECT, options.file)
    fileName.value = options.file.name
    emit('patch', { attachmentId: attachment.id })
  } catch (failure) {
    notifyError(failure, t)
  } finally {
    uploading.value = false
  }
}
</script>

<template>
  <div class="pi">
    <el-form-item :label="t('ui.kernel.print_designer.image_source')">
      <el-radio-group
        :model-value="source"
        data-test="image-source"
        @change="(v) => setSource(String(v))"
      >
        <el-radio-button v-for="name in ['upload', 'url', 'field']" :key="name" :value="name">
          {{ t(`ui.kernel.print_designer.source_${name}`) }}
        </el-radio-button>
      </el-radio-group>
    </el-form-item>

    <el-form-item v-if="source === 'upload'" :error="error('attachmentId')">
      <el-upload
        :show-file-list="false"
        :http-request="(o) => upload(o as unknown as { file: File })"
        accept=".png,.jpg,.jpeg,.svg"
        data-test="image-upload"
      >
        <el-button size="small" :loading="uploading">{{
          t('ui.kernel.print_designer.upload')
        }}</el-button>
      </el-upload>
      <span
        v-if="element.attachmentId"
        class="tw:ml-ui-sm tw:text-ui-xs tw:text-muted"
        data-test="uploaded"
      >
        {{ fileName || t('ui.kernel.print_designer.uploaded') }}
      </span>
      <div class="tw:w-full tw:text-ui-xs tw:text-muted">
        {{ t('ui.kernel.print_designer.upload_hint', { size: MAX_IMAGE_MB }) }}
      </div>
    </el-form-item>

    <el-form-item v-else-if="source === 'url'" :error="error('url')">
      <el-input
        :model-value="element.url ?? ''"
        maxlength="500"
        placeholder="https://"
        data-test="image-url"
        @input="(v: string) => emit('patch', { url: v })"
      />
    </el-form-item>

    <template v-else>
      <el-form-item :label="t('ui.kernel.print_designer.image_field')" :error="error('field')">
        <el-button
          size="small"
          :disabled="nodes.length === 0"
          data-test="image-field"
          @click="picking = true"
        >
          {{ fieldLabel || t('ui.kernel.print_designer.pick_field') }}
        </el-button>
      </el-form-item>
      <el-form-item
        v-if="!multiImage"
        :label="t('ui.kernel.print_designer.image_index')"
        :error="error('index')"
      >
        <el-input-number
          :model-value="element.index ?? 1"
          :min="1"
          :max="fields.maxImagesPerRecord ?? 20"
          :controls="false"
          data-test="image-index"
          @change="(v) => emit('patch', { index: v ?? 1 })"
        />
      </el-form-item>
      <FieldPickerDialog
        v-model="picking"
        :nodes="nodes"
        @pick="(key) => emit('patch', { field: key })"
      />
    </template>

    <el-form-item :label="t('ui.kernel.print_designer.opacity')" :error="error('opacity')">
      <el-slider
        :model-value="element.opacity ?? 100"
        :min="0"
        :max="100"
        data-test="opacity"
        @change="(v) => emit('patch', { opacity: Number(v) })"
      />
    </el-form-item>
    <el-form-item>
      <el-checkbox
        :model-value="element.keepRatio !== false"
        data-test="keep-ratio"
        @change="(v) => emit('patch', { keepRatio: !!v })"
      >
        {{ t('ui.kernel.print_designer.keep_ratio') }}
      </el-checkbox>
    </el-form-item>
  </div>
</template>
