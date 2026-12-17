import type { JobTaskDto } from '@mes/api-client'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'

import { JOB_PAGE_SIZE, useJobStore, type JobApi } from './job.store'

const job = (id: string, status = 'succeeded', extra: Partial<JobTaskDto> = {}): JobTaskDto => ({
  id,
  type: 'import',
  titleKey: 'k',
  titleArgs: {},
  status,
  processed: 0,
  total: 0,
  cancelRequested: false,
  createdAt: '2026-12-16T08:00:00Z',
  ...extra,
})

/** 按服务端顺序（ID 从大到小）生成 n 个任务，ID 为定宽数字，字符串序与数值序一致 */
const desc = (from: number, n: number): JobTaskDto[] =>
  Array.from({ length: n }, (_, i) => job(String(from - i).padStart(4, '0')))

function api(pages: JobTaskDto[][]): JobApi & { listJobs: ReturnType<typeof vi.fn> } {
  const list = vi.fn()
  pages.forEach((p) => list.mockResolvedValueOnce(p))
  return {
    listJobs: list,
    cancelJob: vi.fn((id: string) =>
      Promise.resolve(job(id, 'pending', { cancelRequested: true })),
    ),
    deleteJob: vi.fn(() => Promise.resolve()),
    getJob: vi.fn((id: string) => Promise.resolve(job(id, 'succeeded'))),
    getJobDownload: vi.fn(),
  } as never
}

describe('job store', () => {
  beforeEach(() => setActivePinia(createPinia()))

  it('分页加载：满页时可继续，游标取最后一条', async () => {
    const full = desc(100, JOB_PAGE_SIZE)
    const a = api([full, [job('0050')]])
    const store = useJobStore()
    await store.reload(a)
    expect(store.finished).toBe(false)
    await store.loadMore(a)
    expect(a.listJobs).toHaveBeenLastCalledWith(
      undefined,
      JOB_PAGE_SIZE,
      String(100 - JOB_PAGE_SIZE + 1).padStart(4, '0'),
    )
    expect(store.items).toHaveLength(JOB_PAGE_SIZE + 1)
    expect(store.finished).toBe(true)
  })

  it('筛选以状态传给接口', async () => {
    const a = api([[]])
    const store = useJobStore()
    store.setFilter('failed')
    await store.reload(a)
    expect(a.listJobs).toHaveBeenCalledWith('failed', JOB_PAGE_SIZE, undefined)
  })

  it('刷新按 ID 合并进度并放入新任务；hasActive 随状态变化', async () => {
    const a = api([
      [job('1', 'running', { processed: 1, total: 10 })],
      [job('2', 'pending'), job('1', 'succeeded', { processed: 10, total: 10 })],
    ])
    const store = useJobStore()
    await store.reload(a)
    expect(store.hasActive).toBe(true)
    await store.refresh(a)
    expect(store.items.map((j) => j.id)).toEqual(['2', '1'])
    expect(store.items[1]?.status).toBe('succeeded')
  })

  it('取消用返回的任务替换；删除从列表移除', async () => {
    const a = api([[job('1', 'running'), job('2')]])
    const store = useJobStore()
    await store.reload(a)
    await store.cancel(a, '1')
    expect(store.items[0]?.cancelRequested).toBe(true)
    await store.remove(a, '2')
    expect(store.items.map((j) => j.id)).toEqual(['1'])
  })

  it('重置后在途请求的结果被丢弃', async () => {
    let resolve!: (v: JobTaskDto[]) => void
    const a = api([])
    a.listJobs.mockReturnValueOnce(new Promise((r) => (resolve = r)))
    const store = useJobStore()
    const p = store.reload(a)
    store.reset()
    resolve([job('1')])
    await p
    expect(store.items).toEqual([])
  })

  it('删除前发出的刷新响应返回后，已删任务不会回到列表', async () => {
    let resolve!: (v: JobTaskDto[]) => void
    const a = api([[job('1'), job('2')]])
    const store = useJobStore()
    await store.reload(a)
    a.listJobs.mockReturnValueOnce(new Promise((r) => (resolve = r)))
    const p = store.refresh(a)
    await store.remove(a, '2')
    resolve([job('1'), job('2')])
    await p
    expect(store.items.map((j) => j.id)).toEqual(['1'])
  })

  it('刷新时更靠后的页里未结束的任务按详情更新', async () => {
    const first = desc(100, JOB_PAGE_SIZE)
    const second = [job('0050', 'running', { processed: 1, total: 5 })]
    const a = api([first, second, first])
    const store = useJobStore()
    await store.reload(a)
    await store.loadMore(a)
    expect(store.hasActive).toBe(true)
    await store.refresh(a)
    expect(a.getJob).toHaveBeenCalledWith('0050')
    expect(store.items.find((j) => j.id === '0050')?.status).toBe('succeeded')
    expect(store.hasActive).toBe(false)
  })

  it('刷新的一页与已加载列表没有交集时，以最新一页重新开始分页', async () => {
    const full = desc(500, JOB_PAGE_SIZE)
    const a = api([[job('0001')], full])
    const store = useJobStore()
    await store.reload(a)
    expect(store.finished).toBe(true)
    await store.refresh(a)
    expect(store.items.map((j) => j.id)).toEqual(full.map((j) => j.id))
    expect(store.finished).toBe(false)
  })

  it('上一轮刷新未结束时不再发起新一轮', async () => {
    let resolve!: (v: JobTaskDto[]) => void
    const a = api([[job('1')]])
    const store = useJobStore()
    await store.reload(a)
    a.listJobs.mockReturnValueOnce(new Promise((r) => (resolve = r)))
    const first = store.refresh(a)
    await store.refresh(a)
    expect(a.listJobs).toHaveBeenCalledTimes(2)
    resolve([job('1')])
    await first
  })

  it('删光已加载的一页后，服务端还有更早任务则重新加载', async () => {
    const full = desc(100, JOB_PAGE_SIZE)
    const a = api([full, [job('0050')]])
    const store = useJobStore()
    await store.reload(a)
    for (const j of full) {
      await store.remove(a, j.id)
    }
    expect(store.items.map((j) => j.id)).toEqual(['0050'])
  })

  it('后面页里的任务详情返回 404 时移除，其他失败保留', async () => {
    const first = desc(100, JOB_PAGE_SIZE)
    const a = api([first, [job('0050', 'running'), job('0049', 'running')], first])
    const store = useJobStore()
    await store.reload(a)
    await store.loadMore(a)
    vi.mocked(a.getJob).mockImplementation((id: string) =>
      id === '0050'
        ? Promise.reject({ status: 404, code: 'c', messageKey: 'k', traceId: 't' })
        : Promise.reject(new TypeError('network')),
    )
    await store.refresh(a)
    expect(store.items.some((j) => j.id === '0050')).toBe(false)
    expect(store.items.some((j) => j.id === '0049')).toBe(true)
  })

  it('刷新页的最旧一条不在已加载范围内时，范围内已不存在的任务被移除', async () => {
    // 已加载 40..21；39..21 被删后，服务端第一页是 40、20..2
    const a = api([desc(40, JOB_PAGE_SIZE), [job('0040'), ...desc(20, JOB_PAGE_SIZE - 1)]])
    const store = useJobStore()
    await store.reload(a)
    await store.refresh(a)
    expect(store.items.map((j) => j.id)).toEqual([
      '0040',
      ...desc(20, JOB_PAGE_SIZE - 1).map((j) => j.id),
    ])
  })

  it('刷新页满页且伸到已加载范围之外时，重开分页', async () => {
    // 筛选下初始只有 0100（已到底）；之后更老的任务也符合筛选，刷新返回 0100..0081
    const a = api([[job('0100')], desc(100, JOB_PAGE_SIZE)])
    const store = useJobStore()
    await store.reload(a)
    expect(store.finished).toBe(true)
    await store.refresh(a)
    expect(store.items).toHaveLength(JOB_PAGE_SIZE)
    expect(store.finished).toBe(false)
  })
})
