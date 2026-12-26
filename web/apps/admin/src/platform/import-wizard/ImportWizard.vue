<script setup lang="ts">
// 导入向导（FE-303，F-K09）：下载模板 → 上传文件并选择模式 → 试导入（只校验不落库）→ 正式导入，结果与错误回执下载。
// 导入本身是后台任务：提交后轮询任务详情；有失败行时结果文件是错误回执。
import { UploadFilled } from '@element-plus/icons-vue'
import type { JobTaskDto } from '@mes/api-client'
import type { UploadFile, UploadInstance } from 'element-plus'
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import ImportResultPanel from './ImportResultPanel.vue'
import { useApi } from '@/platform/api/api-clients'
import { openDownloadUrl, saveFile } from '@/platform/api/download'
import { notifyError } from '@/platform/api/errors'

import {
  canCommit,
  isFinished,
  parseImportResult,
  type ImportMode,
  type ImportResultDto,
} from './import-result'

const props = defineProps<{ objectCode: string }>()
const emit = defineEmits<{ imported: [result: ImportResultDto] }>()
const open = defineModel<boolean>('open', { default: false })

const POLL_MS = 1500

const { t, te } = useI18n()
const api = useApi()

const file = ref<File | null>(null)
const upload = ref<UploadInstance>()
const mode = ref<ImportMode>('partial')
const submitting = ref(false)
const job = ref<JobTaskDto | null>(null)
const dryRunDone = ref(false)
const downloading = ref(false)
let timer: ReturnType<typeof setTimeout> | null = null
/** 递增序号：关闭 / 重置后，在途的轮询结果丢弃 */
let session = 0

const result = computed(() => (job.value ? parseImportResult(job.value) : null))
const committed = computed(() => !!result.value?.committed)
const running = computed(() => !!job.value && !isFinished(job.value))
const failedJob = computed(
  () => !!job.value && isFinished(job.value) && job.value.status !== 'succeeded',
)
/** 当前步骤：0 下载模板，1 上传文件，2 试导入，3 导入结果；导入完成后整条置为完成（4） */
const step = computed(() => {
  if (!job.value) {
    return 1
  }
  if (!result.value || result.value.dryRun) {
    return 2
  }
  return committed.value ? 4 : 3
})
const showCommit = computed(
  () =>
    !!result.value?.dryRun &&
    !running.value &&
    canCommit(result.value, mode.value) &&
    !submitting.value,
)
const hasReceipt = computed(() => !!job.value?.hasResultFile && job.value.status === 'succeeded')
const errorText = computed(() => {
  const key = job.value?.errorKey
  if (!key) {
    return t('ui.kernel.job.error.unexpected')
  }
  return te(key) ? t(key, { ...job.value?.errorArgs }) : t('ui.kernel.job.error.unexpected')
})
const percent = computed(() =>
  job.value && job.value.total > 0
    ? Math.min(100, Math.floor((job.value.processed / job.value.total) * 100))
    : 0,
)

function stopPolling(): void {
  if (timer) {
    clearTimeout(timer)
    timer = null
  }
}

function poll(id: string, mine: number): void {
  timer = setTimeout(async () => {
    try {
      const next = await api.kernel.getJob(id)
      if (mine !== session) {
        return
      }
      job.value = next
      if (isFinished(next)) {
        onFinished(next)
        return
      }
    } catch {
      // 读取失败不打扰用户，下一轮再读
      if (mine !== session) {
        return
      }
    }
    poll(id, mine)
  }, POLL_MS)
}

function onFinished(finished: JobTaskDto): void {
  const parsed = parseImportResult(finished)
  if (finished.status === 'succeeded' && parsed) {
    if (parsed.dryRun) {
      dryRunDone.value = true
    } else if (parsed.committed) {
      emit('imported', parsed)
    }
  }
}

async function submit(dryRun: boolean): Promise<void> {
  if (!file.value || submitting.value) {
    return
  }
  submitting.value = true
  const mine = ++session
  stopPolling()
  try {
    const accepted = await api.kernel.importObject(
      props.objectCode,
      { data: file.value, fileName: file.value.name },
      mode.value,
      dryRun,
    )
    if (mine !== session) {
      return
    }
    dryRunDone.value = false
    job.value = {
      id: accepted.taskId,
      type: 'import',
      titleKey: '',
      titleArgs: {},
      status: 'pending',
      processed: 0,
      total: 0,
      cancelRequested: false,
      createdAt: '',
    }
    poll(accepted.taskId, mine)
  } catch (error) {
    notifyError(error, t)
  } finally {
    submitting.value = false
  }
}

async function downloadTemplate(): Promise<void> {
  try {
    saveFile(await api.kernel.downloadImportTemplate(props.objectCode), `${props.objectCode}.xlsx`)
  } catch (error) {
    notifyError(error, t)
  }
}

async function downloadReceipt(): Promise<void> {
  if (!job.value || downloading.value) {
    return
  }
  downloading.value = true
  try {
    const target = await api.kernel.getJobDownload(job.value.id)
    openDownloadUrl(target.url, target.fileName)
  } catch (error) {
    notifyError(error, t)
  } finally {
    downloading.value = false
  }
}

function pick(uploaded: UploadFile): void {
  if (submitting.value) {
    return
  }
  file.value = uploaded.raw ?? null
}

function clearFile(): void {
  file.value = null
}

/** 回到第一步重新选择文件 */
function restart(): void {
  session++
  stopPolling()
  job.value = null
  dryRunDone.value = false
  file.value = null
  // 上传组件自己也记着已选文件（计入 limit），重置时一并清掉，否则重新打开后选不了新文件
  upload.value?.clearFiles()
}

watch(open, (value) => {
  if (!value) {
    restart()
    mode.value = 'partial'
  }
})
onBeforeUnmount(() => {
  session++
  stopPolling()
})
</script>

<template>
  <el-dialog
    v-model="open"
    :title="t('ui.kernel.import.wizard.title', { object: t(`ui.${objectCode}.title`) })"
    width="640px"
    append-to-body
  >
    <el-steps :active="step" finish-status="success" align-center class="import-wizard__steps">
      <el-step :title="t('ui.kernel.import.wizard.step.template')" />
      <el-step :title="t('ui.kernel.import.wizard.step.upload')" />
      <el-step :title="t('ui.kernel.import.wizard.step.dry_run')" />
      <el-step :title="t('ui.kernel.import.wizard.step.result')" />
    </el-steps>

    <div v-if="!job" class="import-wizard__body tw:flex tw:flex-col tw:gap-[12px] tw:min-h-[220px]">
      <p class="import-wizard__hint">{{ t('ui.kernel.import.wizard.template_hint') }}</p>
      <el-button class="import-wizard__template" @click="downloadTemplate">
        {{ t('ui.kernel.import.wizard.download_template') }}
      </el-button>
      <el-upload
        ref="upload"
        :disabled="submitting"
        drag
        :auto-upload="false"
        :limit="1"
        accept=".xlsx"
        :show-file-list="!!file"
        :on-change="pick"
        :on-remove="clearFile"
        class="import-wizard__upload"
      >
        <el-icon><UploadFilled /></el-icon>
        <div>{{ t('ui.kernel.import.wizard.upload_hint') }}</div>
      </el-upload>
      <el-form label-position="top" class="import-wizard__mode">
        <el-form-item :label="t('ui.kernel.import.wizard.mode')">
          <el-radio-group v-model="mode">
            <el-radio value="partial">{{ t('ui.kernel.import.wizard.mode.partial') }}</el-radio>
            <el-radio value="all">{{ t('ui.kernel.import.wizard.mode.all') }}</el-radio>
          </el-radio-group>
          <div class="import-wizard__mode-hint">
            {{ t(`ui.kernel.import.wizard.mode.${mode}_hint`) }}
          </div>
        </el-form-item>
      </el-form>
    </div>

    <div v-else class="import-wizard__body tw:flex tw:flex-col tw:gap-[12px] tw:min-h-[220px]">
      <template v-if="running">
        <p class="import-wizard__hint">
          {{ t('ui.kernel.import.wizard.running') }}
        </p>
        <el-progress
          :percentage="job!.total > 0 ? percent : 100"
          :indeterminate="job!.total <= 0"
          :duration="2"
          :show-text="job!.total > 0"
        />
      </template>
      <el-alert v-else-if="failedJob" type="error" show-icon :closable="false" :title="errorText" />
      <ImportResultPanel
        v-else-if="result"
        :result="result"
        :mode="mode"
        :has-receipt="hasReceipt"
        :downloading="downloading"
        @download-receipt="downloadReceipt"
      />
    </div>

    <template #footer>
      <template v-if="!job">
        <el-button @click="open = false">{{ t('common.action.cancel') }}</el-button>
        <el-button type="primary" :disabled="!file" :loading="submitting" @click="submit(true)">
          {{ t('ui.kernel.import.wizard.dry_run') }}
        </el-button>
      </template>
      <template v-else-if="running">
        <el-button @click="open = false">{{ t('ui.kernel.import.wizard.background') }}</el-button>
      </template>
      <template v-else>
        <el-button v-if="!committed" @click="restart">
          {{ t('ui.kernel.import.wizard.reselect') }}
        </el-button>
        <el-button @click="open = false">{{ t('common.action.close') }}</el-button>
        <el-button v-if="showCommit" type="primary" :loading="submitting" @click="submit(false)">
          {{ t('ui.kernel.import.wizard.commit') }}
        </el-button>
      </template>
    </template>
  </el-dialog>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.import-wizard__steps {
  @apply tw:mb-[24px];
}

.import-wizard__hint,
.import-wizard__mode-hint {
  @apply tw:m-0 tw:text-muted tw:text-[length:13px];
}

.import-wizard__template {
  @apply tw:self-start;
}

.import-wizard__summary {
  @apply tw:mt-[4px];
}
</style>
