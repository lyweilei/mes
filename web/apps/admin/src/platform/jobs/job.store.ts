import type { JobTaskDto } from '@mes/api-client'
import { defineStore } from 'pinia'
import { computed, ref } from 'vue'

import type { ApiClients } from '@/platform/api/api-clients'

export const JOB_PAGE_SIZE = 20
/** 有未结束任务时的轮询间隔 */
export const JOB_POLL_INTERVAL_MS = 3000

export type JobApi = Pick<
  ApiClients['kernel'],
  'listJobs' | 'cancelJob' | 'deleteJob' | 'getJobDownload'
>
/** 状态筛选：空串为全部 */
export type JobFilter = '' | 'pending' | 'running' | 'succeeded' | 'failed' | 'cancelled'

const ACTIVE = new Set(['pending', 'running'])
export const isJobActive = (job: Pick<JobTaskDto, 'status'>): boolean => ACTIVE.has(job.status)

/**
 * 任务中心状态（FE-304，F-K09）：我的任务列表（游标分页，新的在前）。
 * 进度以服务端为准：由组件在有未结束任务时定时 {@link refresh}，只刷新已加载的范围。
 */
export const useJobStore = defineStore('jobs', () => {
  const items = ref<JobTaskDto[]>([])
  const filter = ref<JobFilter>('')
  const loading = ref(false)
  const finished = ref(false)
  /** 递增的加载序号：切换筛选 / 重置后，旧请求的结果丢弃 */
  let generation = 0

  const hasActive = computed(() => items.value.some(isJobActive))

  async function fetchPage(api: JobApi, reset: boolean): Promise<void> {
    if (loading.value && !reset) {
      return
    }
    const mine = ++generation
    loading.value = true
    try {
      const beforeId = reset ? undefined : items.value[items.value.length - 1]?.id
      const page = await api.listJobs(filter.value || undefined, JOB_PAGE_SIZE, beforeId)
      if (mine !== generation) {
        return
      }
      const known = new Set(items.value.map((j) => j.id))
      items.value = reset ? page : [...items.value, ...page.filter((j) => !known.has(j.id))]
      finished.value = page.length < JOB_PAGE_SIZE
    } finally {
      if (mine === generation) {
        loading.value = false
      }
    }
  }

  const reload = (api: JobApi): Promise<void> => fetchPage(api, true)
  const loadMore = (api: JobApi): Promise<void> =>
    finished.value ? Promise.resolve() : fetchPage(api, false)

  /** 轮询：重读第一页并按 ID 合并进已加载的列表（不动更靠后的页，也不改变分页游标） */
  async function refresh(api: JobApi): Promise<void> {
    if (loading.value) {
      return
    }
    const mine = generation
    const page = await api.listJobs(filter.value || undefined, JOB_PAGE_SIZE)
    if (mine !== generation || loading.value) {
      return
    }
    const fresh = new Map(page.map((j) => [j.id, j]))
    const oldestFresh = page[page.length - 1]?.id
    const known = new Set(items.value.map((j) => j.id))
    const added = page.filter((j) => !known.has(j.id))
    let merged = items.value.map((j) => fresh.get(j.id) ?? j)
    // 筛选下状态变化的任务会从第一页范围内消失：本页范围内已不在返回结果里的，说明不再符合筛选或已被删除
    if (oldestFresh && page.length >= JOB_PAGE_SIZE) {
      const idx = merged.findIndex((j) => j.id === oldestFresh)
      merged = merged.filter((j, i) => i > idx || fresh.has(j.id))
    } else {
      merged = merged.filter((j) => fresh.has(j.id))
      finished.value = true
    }
    items.value = [...added, ...merged]
  }

  function setFilter(value: JobFilter): void {
    filter.value = value
  }

  async function cancel(api: JobApi, id: string): Promise<void> {
    const updated = await api.cancelJob(id)
    replace(updated)
  }

  async function remove(api: JobApi, id: string): Promise<void> {
    await api.deleteJob(id)
    items.value = items.value.filter((j) => j.id !== id)
  }

  function replace(job: JobTaskDto): void {
    items.value = items.value.map((j) => (j.id === job.id ? job : j))
  }

  function reset(): void {
    generation++
    items.value = []
    filter.value = ''
    loading.value = false
    finished.value = false
  }

  return {
    items,
    filter,
    loading,
    finished,
    hasActive,
    reload,
    loadMore,
    refresh,
    setFilter,
    cancel,
    remove,
    reset,
  }
})
