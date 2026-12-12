<script setup lang="ts">
import { ElMessage } from 'element-plus'
import type { UploadRequestOptions } from 'element-plus'
import { computed, reactive, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { errorText, notifyError } from '@/platform/api/errors'

import {
  checkFile,
  downloadAttachment,
  isImageName,
  previewUrl,
  uploadAttachment,
} from './attachment-upload'

/**
 * 附件上传 / 展示组件（FE-107，F-K11）：多文件直传、进度、图片预览、下载、移除。
 * 值是附件 ID 数组（契约 §3.1），已有 ID 的文件名取 `names`（记录的 display，与 ID 同序）或按需向后端查。
 * 「移除」只把附件从当前值里去掉，不删除附件本身：它可能已被单据引用（ADR 0044 引用计数待 BE-301）。
 */
const props = defineProps<{
  /** 附件所属业务对象（决定上传权限与类型 / 大小默认），如 `basedata.material` */
  objectCode: string
  /** 字段配置的最多文件数 */
  maxCount?: number | null
  accept?: readonly string[] | null
  maxSizeMb?: number | null
  /** 与 modelValue 同序的文件名（记录的 display） */
  names?: readonly string[] | null
  readonly?: boolean
}>()
const ids = defineModel<string[]>({ required: true })
const emit = defineEmits<{ change: [] }>()

const { t } = useI18n()
const api = useApi()

interface Meta {
  name: string
}
/** 已知文件名 */
const known = reactive(new Map<string, Meta>())
/** 正在上传的文件：文件名与进度 */
const uploading = ref<{ key: number; name: string; percent: number }[]>([])
const previewing = ref<string | null>(null)
let counter = 0

const rows = computed(() => ids.value.map((id) => ({ id, name: known.get(id)?.name ?? id })))
const full = computed(
  () => props.maxCount != null && ids.value.length + uploading.value.length >= props.maxCount,
)
const acceptAttr = computed(() => (props.accept ?? []).join(','))

/** 补齐文件名：先用 display，缺的向后端取（取不到就显示 ID） */
async function resolveNames(): Promise<void> {
  ids.value.forEach((id, index) => {
    const name = props.names?.[index]
    if (name && !known.has(id)) {
      known.set(id, { name })
    }
  })
  for (const id of ids.value.filter((item) => !known.has(item))) {
    known.set(id, { name: id })
    try {
      known.set(id, { name: (await api.kernel.getAttachment(id)).fileName })
    } catch {
      // 无权查看或已不存在：保持显示 ID
    }
  }
}

function problemText(file: File): string | null {
  const problem = checkFile(file, { accept: props.accept, maxSizeMb: props.maxSizeMb })
  return problem ? t(problem.messageKey, problem.args) : null
}

function beforeUpload(file: File): boolean {
  if (props.maxCount != null && ids.value.length + uploading.value.length >= props.maxCount) {
    ElMessage.error(t('ui.kernel.attachment.too_many', { max: props.maxCount }))
    return false
  }
  const problem = problemText(file)
  if (problem) {
    ElMessage.error(problem)
    return false
  }
  return true
}

async function start(options: UploadRequestOptions): Promise<void> {
  const file = options.file
  const item = reactive({ key: ++counter, name: file.name, percent: 0 })
  uploading.value.push(item)
  try {
    const saved = await uploadAttachment(api, props.objectCode, file, (percent) => {
      item.percent = percent
    })
    known.set(saved.id, { name: saved.fileName })
    ids.value = [...ids.value, saved.id]
    emit('change')
  } catch (error) {
    notifyError(error, t)
  } finally {
    uploading.value = uploading.value.filter((entry) => entry.key !== item.key)
  }
}

function remove(id: string): void {
  ids.value = ids.value.filter((item) => item !== id)
  emit('change')
}

async function download(id: string): Promise<void> {
  try {
    await downloadAttachment(api, id)
  } catch (error) {
    ElMessage.error(errorText(error, t))
  }
}

const previewSrc = ref<string[]>([])
async function preview(id: string): Promise<void> {
  try {
    previewSrc.value = [await previewUrl(api, id)]
    previewing.value = id
  } catch (error) {
    notifyError(error, t)
  }
}

watch(
  () => [ids.value, props.names] as const,
  () => void resolveNames(),
  { immediate: true },
)
</script>

<template>
  <div class="attachment">
    <el-upload
      v-if="!readonly"
      multiple
      :show-file-list="false"
      :accept="acceptAttr"
      :disabled="full"
      :before-upload="beforeUpload"
      :http-request="start"
    >
      <el-button :disabled="full">{{ t('ui.kernel.attachment.upload') }}</el-button>
    </el-upload>
    <div v-if="rows.length === 0 && uploading.length === 0 && readonly" class="attachment__empty">
      {{ t('common.state.empty') }}
    </div>
    <ul class="attachment__list">
      <li v-for="row in rows" :key="row.id" class="attachment__row">
        <span class="attachment__name">{{ row.name }}</span>
        <el-button v-if="isImageName(row.name)" link type="primary" @click="preview(row.id)">
          {{ t('ui.kernel.attachment.preview') }}
        </el-button>
        <el-button link type="primary" @click="download(row.id)">
          {{ t('ui.kernel.attachment.download') }}
        </el-button>
        <el-button v-if="!readonly" link type="danger" @click="remove(row.id)">
          {{ t('ui.kernel.attachment.remove') }}
        </el-button>
      </li>
      <li v-for="item in uploading" :key="item.key" class="attachment__row">
        <span class="attachment__name">{{ item.name }}</span>
        <el-progress class="attachment__progress" :percentage="item.percent" />
      </li>
    </ul>
    <el-image-viewer
      v-if="previewing"
      :url-list="previewSrc"
      teleported
      @close="previewing = null"
    />
    <div v-if="!readonly && (maxCount != null || maxSizeMb != null)" class="attachment__hint">
      {{
        t('ui.kernel.attachment.hint', {
          count: maxCount ?? '-',
          size: maxSizeMb ?? '-',
        })
      }}
    </div>
  </div>
</template>

<style scoped>
.attachment__list {
  margin: 0;
  padding: 0;
  list-style: none;
}

.attachment__row {
  display: flex;
  gap: var(--el-spacing-sm, 8px);
  align-items: center;
  min-height: 32px;
}

.attachment__name {
  flex: 1;
  min-width: 0;
  word-break: break-all;
}

.attachment__progress {
  flex: 1;
}

.attachment__empty {
  color: var(--el-text-color-placeholder);
}

.attachment__hint {
  font-size: var(--el-font-size-extra-small);
  line-height: 1.5;
  color: var(--el-text-color-secondary);
}
</style>
