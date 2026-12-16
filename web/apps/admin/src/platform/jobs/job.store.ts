import { isProblemDetails, type JobTaskDto } from '@mes/api-client'
import { defineStore } from 'pinia'
import { computed, ref } from 'vue'

import type { ApiClients } from '@/platform/api/api-clients'

export const JOB_PAGE_SIZE = 20
/** 有未结束任务时的轮询间隔 */
export const JOB_POLL_INTERVAL_MS = 3000

export type JobApi = Pick<
  ApiClients['kernel'],
  'listJobs' | 'getJob' | 'cancelJob' | 'deleteJob' | 'getJobDownload'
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
  /** 本会话已删除的任务：删除前发出、之后才返回的读取响应是更早的快照，不能把它们放回列表 */
  const deleted = new Set<string>()
  /** 轮询刷新在途：上一轮没结束时不再发起新一轮，较早的快照不会盖掉较新的 */
  let refreshing = false

  const hasActive = computed(() => items.value.some(isJobActive))

  async function fetchPage(api: JobApi, reset: boolean): Promise<void> {
    if (loading.value && !reset) {
      return
    }
    const mine = ++generation
    loading.value = true
    try {
      const beforeId = reset ? undefined : items.value[items.value.length - 1]?.id
      const raw = await api.listJobs(filter.value || undefined, JOB_PAGE_SIZE, beforeId)
      if (mine !== generation) {
        return
      }
      const page = raw.filter((j) => !deleted.has(j.id))
      const known = new Set(items.value.map((j) => j.id))
      items.value = reset ? page : [...items.value, ...page.filter((j) => !known.has(j.id))]
      finished.value = raw.length < JOB_PAGE_SIZE
    } finally {
      if (mine === generation) {
        loading.value = false
      }
    }
  }

  const reload = (api: JobApi): Promise<void> => fetchPage(api, true)
  const loadMore = (api: JobApi): Promise<void> =>
    finished.value ? Promise.resolve() : fetchPage(api, false)

  /**
   * 轮询：重读第一页并按 ID 合并；更靠后的页里仍未结束的任务按详情逐个刷新
   * （列表按 ID 排序，老任务完成后不会移进第一页）。不改变分页游标。
   */
  async function refresh(api: JobApi): Promise<void> {
    if (loading.value || refreshing) {
      return
    }
    refreshing = true
    try {
      await doRefresh(api)
    } finally {
      refreshing = false
    }
  }

  async function doRefresh(api: JobApi): Promise<void> {
    const mine = generation
    const raw = await api.listJobs(filter.value || undefined, JOB_PAGE_SIZE)
    if (mine !== generation || loading.value) {
      return
    }
    const page = raw.filter((j) => !deleted.has(j.id))
    const fresh = new Map(page.map((j) => [j.id, j]))
    const known = new Set(items.value.map((j) => j.id))
    const added = page.filter((j) => !known.has(j.id))
    const oldestFresh = raw[raw.length - 1]?.id
    const full = raw.length >= JOB_PAGE_SIZE
    // 页满且与已加载的列表没有交集：两次刷新之间新增超过一页，中间有缺口，直接以最新一页重新开始分页
    if (oldestFresh && full && !items.value.some((j) => fresh.has(j.id))) {
      items.value = page
      finished.value = false
      return
    }
    // 刷新页是满页且伸到了已加载范围之外（如筛选下更老的任务变成了符合筛选的状态）：后面还有更多，重开分页
    const oldestLoaded = items.value[items.value.length - 1]?.id
    if (full && oldestFresh && (!oldestLoaded || oldestFresh < oldestLoaded)) {
      finished.value = false
    }
    // 服务端按 ID（UUID v7，字符串序即时间序）倒序：新的一页覆盖 ID 不小于其最旧一条的范围，
    // 范围内已不在返回结果里的任务不再符合筛选或已被删除；范围之外（更老的页）保持原样
    const covered = (id: string): boolean => !full || (!!oldestFresh && id >= oldestFresh)
    const merged = items.value
      .map((j) => fresh.get(j.id) ?? j)
      .filter((j) => fresh.has(j.id) || !covered(j.id))
    const stale = merged.filter((j) => isJobActive(j) && !fresh.has(j.id))
    const details = new Map<string, JobTaskDto>()
    const gone = new Set<string>()
    await Promise.all(
      stale.map((j) =>
        api
          .getJob(j.id)
          .then((d) => details.set(j.id, d))
          .catch((e: unknown) => {
            // 任务已不存在（被其他页面删除或已过保留期）：不再显示；其余失败保持原样，下一轮再读
            if (isProblemDetails(e) && e.status === 404) {
              gone.add(j.id)
            }
          }),
      ),
    )
    if (mine !== generation) {
      return
    }
    // 详情请求期间删除的任务不再显示；筛选下状态已变的任务不再符合筛选，下次重新加载时体现
    // 按 ID 倒序排回服务端顺序（新增的未必比已加载的更新）
    items.value = [
      ...added,
      ...merged
        .filter((j) => !deleted.has(j.id) && !gone.has(j.id))
        .map((j) => details.get(j.id) ?? j),
    ].sort((x, y) => (x.id < y.id ? 1 : x.id > y.id ? -1 : 0))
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
    deleted.add(id)
    items.value = items.value.filter((j) => j.id !== id)
    // 已加载的一页都删完而服务端还有更早的任务：取下一页，不能留空列表
    if (items.value.length === 0 && !finished.value) {
      await reload(api).catch(() => undefined)
    }
  }

  function replace(job: JobTaskDto): void {
    items.value = items.value.map((j) => (j.id === job.id ? job : j))
  }

  function reset(): void {
    generation++
    deleted.clear()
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
