<script setup lang="ts">
// 任务中心入口（FE-304，F-K09）：顶栏按钮，抽屉内列出我的后台任务（导入 / 导出 / 打印等）的状态与进度，
// 可取消、删除、下载结果文件。有未结束的任务时定时刷新进度。
import { List } from '@element-plus/icons-vue'
import type { JobTaskDto } from '@mes/api-client'
import { ElMessageBox } from 'element-plus'
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'

import { isJobActive, JOB_POLL_INTERVAL_MS, useJobStore, type JobFilter } from './job.store'

const { t, te } = useI18n()
const api = useApi()
const store = useJobStore()

const open = ref(false)
const busy = ref(new Set<string>())
let timer: ReturnType<typeof setInterval> | null = null

const FILTERS: JobFilter[] = ['', 'running', 'succeeded', 'failed', 'cancelled']
const STATUS_TAG: Record<string, 'info' | 'primary' | 'success' | 'danger' | 'warning'> = {
  pending: 'info',
  running: 'primary',
  succeeded: 'success',
  failed: 'danger',
  cancelled: 'warning',
}

async function run(action: () => Promise<void>): Promise<void> {
  try {
    await action()
  } catch (error) {
    notifyError(error, t)
  }
}

async function runOn(job: JobTaskDto, action: () => Promise<void>): Promise<void> {
  if (busy.value.has(job.id)) {
    return
  }
  busy.value = new Set(busy.value).add(job.id)
  try {
    await run(action)
  } finally {
    const next = new Set(busy.value)
    next.delete(job.id)
    busy.value = next
  }
}

function stopPolling(): void {
  if (timer) {
    clearInterval(timer)
    timer = null
  }
}

// 抽屉开着且有未结束的任务时才轮询；读取失败不打扰用户，下次再读
function syncPolling(): void {
  if (open.value && store.hasActive) {
    timer ??= setInterval(
      () => void store.refresh(api.kernel).catch(() => undefined),
      JOB_POLL_INTERVAL_MS,
    )
  } else {
    stopPolling()
  }
}

watch([open, () => store.hasActive], syncPolling)
onBeforeUnmount(stopPolling)

function toggle(): void {
  open.value = !open.value
  if (open.value) {
    void run(() => store.reload(api.kernel))
  }
}

function changeFilter(value: string | number | boolean | undefined): void {
  store.setFilter(value as JobFilter)
  void run(() => store.reload(api.kernel))
}

function formatTime(value: string): string {
  const d = new Date(value)
  const p = (n: number): string => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}`
}

function formatSize(bytes: number): string {
  if (bytes < 1024) {
    return `${bytes} B`
  }
  return bytes < 1024 * 1024
    ? `${(bytes / 1024).toFixed(1)} KB`
    : `${(bytes / 1024 / 1024).toFixed(1)} MB`
}

const titleOf = (job: JobTaskDto): string =>
  te(job.titleKey) ? t(job.titleKey, { ...job.titleArgs }) : job.type
const statusText = (job: JobTaskDto): string =>
  job.cancelRequested && isJobActive(job)
    ? t('ui.kernel.jobs.cancelling')
    : t(`enum.kernel.job_status.${job.status}`)
const errorOf = (job: JobTaskDto): string => {
  if (!job.errorKey) {
    return ''
  }
  return te(job.errorKey)
    ? t(job.errorKey, { ...job.errorArgs })
    : t('ui.kernel.job.error.unexpected')
}
// 总量未知（0）时不显示百分比，进度条走不确定动画
const percentOf = (job: JobTaskDto): number =>
  job.total > 0 ? Math.min(100, Math.floor((job.processed / job.total) * 100)) : 0
const fileOf = (job: JobTaskDto): string =>
  job.resultFileSize == null
    ? (job.resultFileName ?? '')
    : `${job.resultFileName ?? ''} (${formatSize(job.resultFileSize)})`
const canDownload = (job: JobTaskDto): boolean => job.status === 'succeeded' && !!job.hasResultFile
const canDelete = (job: JobTaskDto): boolean => !isJobActive(job)

const emptyVisible = computed(() => !store.items.length && !store.loading)

function download(job: JobTaskDto): Promise<void> {
  return runOn(job, async () => {
    const file = await api.kernel.getJobDownload(job.id)
    // 短时效地址，由存储服务直接响应下载
    const link = document.createElement('a')
    link.href = file.url
    link.download = file.fileName
    link.style.display = 'none'
    document.body.append(link)
    link.click()
    link.remove()
  })
}

function cancel(job: JobTaskDto): Promise<void> {
  return runOn(job, () => store.cancel(api.kernel, job.id))
}

async function remove(job: JobTaskDto): Promise<void> {
  try {
    await ElMessageBox.confirm(t('ui.kernel.jobs.delete_confirm'), t('ui.kernel.jobs.title'), {
      type: 'warning',
    })
  } catch {
    return
  }
  await runOn(job, () => store.remove(api.kernel, job.id))
}
</script>

<template>
  <div class="task-center">
    <el-badge :value="store.items.filter(isJobActive).length" :max="99" :hidden="!store.hasActive">
      <el-button
        class="task-center__button"
        circle
        :icon="List"
        :aria-label="t('ui.kernel.jobs.title')"
        @click="toggle"
      />
    </el-badge>
    <el-drawer v-model="open" :title="t('ui.kernel.jobs.title')" size="460px" append-to-body>
      <div class="task-center__toolbar">
        <el-radio-group :model-value="store.filter" size="small" @change="changeFilter">
          <el-radio-button v-for="f in FILTERS" :key="f" :value="f">
            {{ f ? t(`enum.kernel.job_status.${f}`) : t('ui.kernel.jobs.filter.all') }}
          </el-radio-button>
        </el-radio-group>
        <el-button link type="primary" @click="run(() => store.reload(api.kernel))">
          {{ t('ui.kernel.jobs.refresh') }}
        </el-button>
      </div>
      <el-empty v-if="emptyVisible" :description="t('common.state.empty')" />
      <ul v-else v-loading="store.loading && !store.items.length" class="task-center__list">
        <li v-for="job in store.items" :key="job.id" class="task-center__item">
          <div class="task-center__head">
            <span class="task-center__title">{{ titleOf(job) }}</span>
            <el-tag size="small" :type="STATUS_TAG[job.status] ?? 'info'">
              {{ statusText(job) }}
            </el-tag>
          </div>
          <el-progress
            v-if="isJobActive(job)"
            class="task-center__progress"
            :percentage="job.total > 0 ? percentOf(job) : 100"
            :indeterminate="job.total <= 0"
            :duration="2"
            :show-text="job.total > 0"
          />
          <div v-if="isJobActive(job) && job.total > 0" class="task-center__meta">
            {{ t('ui.kernel.jobs.progress', { processed: job.processed, total: job.total }) }}
          </div>
          <div v-if="job.status === 'failed'" class="task-center__error">{{ errorOf(job) }}</div>
          <div v-if="canDownload(job)" class="task-center__meta">{{ fileOf(job) }}</div>
          <div class="task-center__foot">
            <span class="task-center__meta">{{ formatTime(job.createdAt) }}</span>
            <span class="task-center__actions">
              <el-button
                v-if="canDownload(job)"
                link
                type="primary"
                :disabled="busy.has(job.id)"
                @click="download(job)"
              >
                {{ t('ui.kernel.jobs.download') }}
              </el-button>
              <el-button
                v-if="isJobActive(job) && !job.cancelRequested"
                link
                type="warning"
                :disabled="busy.has(job.id)"
                @click="cancel(job)"
              >
                {{ t('common.action.cancel') }}
              </el-button>
              <el-button
                v-if="canDelete(job)"
                link
                type="danger"
                :disabled="busy.has(job.id)"
                @click="remove(job)"
              >
                {{ t('common.action.delete') }}
              </el-button>
            </span>
          </div>
        </li>
      </ul>
      <div v-if="store.items.length" class="task-center__more">
        <el-button
          v-if="!store.finished"
          link
          :loading="store.loading"
          @click="run(() => store.loadMore(api.kernel))"
        >
          {{ t('ui.kernel.messages.load_more') }}
        </el-button>
        <span v-else class="task-center__meta">{{ t('ui.kernel.messages.no_more') }}</span>
      </div>
    </el-drawer>
  </div>
</template>

<style scoped>
.task-center {
  display: inline-flex;
  margin-right: 16px;
}

.task-center__toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 12px;
}

.task-center__list {
  margin: 0;
  padding: 0;
  list-style: none;
}

.task-center__item {
  padding: 10px 8px;
  border-bottom: 1px solid var(--el-border-color-lighter);
}

.task-center__head,
.task-center__foot {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.task-center__title {
  color: var(--el-text-color-primary);
  font-weight: 600;
}

.task-center__progress {
  margin-top: 8px;
}

.task-center__meta {
  margin-top: 4px;
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-secondary);
}

.task-center__error {
  margin-top: 4px;
  font-size: var(--el-font-size-small);
  color: var(--el-color-danger);
}

.task-center__more {
  padding: 12px 0;
  text-align: center;
}
</style>
