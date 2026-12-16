import type { JobTaskDto } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import TaskCenter from './TaskCenter.vue'

const i18n = createAppI18n()

const base: JobTaskDto = {
  id: 'j1',
  type: 'print',
  titleKey: 'ui.kernel.print.job.title',
  titleArgs: { object: 'PO', count: '3' },
  status: 'running',
  processed: 3,
  total: 10,
  cancelRequested: false,
  createdAt: '2026-12-16T08:00:00Z',
}
const done: JobTaskDto = {
  ...base,
  id: 'j2',
  status: 'succeeded',
  hasResultFile: true,
  resultFileName: 'a.pdf',
  resultFileSize: 2048,
}
const failed: JobTaskDto = {
  ...base,
  id: 'j3',
  status: 'failed',
  errorKey: 'ui.kernel.job.error.unexpected',
}

async function mountCenter(jobs: JobTaskDto[]) {
  setActivePinia(createPinia())
  const kernel = {
    listJobs: vi.fn(() => Promise.resolve(jobs)),
    cancelJob: vi.fn((id: string) => Promise.resolve({ ...base, id, cancelRequested: true })),
    deleteJob: vi.fn(() => Promise.resolve()),
    getJobDownload: vi.fn(() =>
      Promise.resolve({ url: 'http://x/a.pdf', fileName: 'a.pdf', expiresAt: '' }),
    ),
  }
  const wrapper = mount(TaskCenter, {
    global: {
      plugins: [ElementPlus, i18n],
      provide: { [API_CLIENTS as symbol]: { kernel } as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  await wrapper.find('.task-center__button').trigger('click')
  await flushPromises()
  return { kernel, wrapper }
}

const text = (): string => document.body.textContent ?? ''

describe('TaskCenter', () => {
  beforeEach(() => {
    document.body.innerHTML = ''
  })
  afterEach(() => vi.restoreAllMocks())

  it('打开抽屉读取任务，显示标题、状态、进度与失败原因', async () => {
    const { kernel } = await mountCenter([base, done, failed])
    expect(kernel.listJobs).toHaveBeenCalled()
    expect(text()).toContain('打印PO（3 条）')
    expect(text()).toContain('已处理 3 / 10')
    expect(text()).toContain('执行中')
    expect(text()).toContain('a.pdf')
    expect(text()).toContain(i18n.global.t('ui.kernel.job.error.unexpected'))
  })

  it('取消执行中的任务', async () => {
    const { kernel } = await mountCenter([base])
    const btn = [...document.querySelectorAll('button')].find((b) =>
      b.textContent?.includes('取消'),
    )
    btn?.click()
    await flushPromises()
    expect(kernel.cancelJob).toHaveBeenCalledWith('j1')
    expect(text()).toContain('取消中')
  })

  it('下载结果取短时效地址', async () => {
    const { kernel } = await mountCenter([done])
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined)
    const btn = [...document.querySelectorAll('button')].find((b) =>
      b.textContent?.includes('下载结果'),
    )
    btn?.click()
    await flushPromises()
    expect(kernel.getJobDownload).toHaveBeenCalledWith('j2')
    expect(click).toHaveBeenCalled()
  })

  it('没有任务时显示空状态', async () => {
    await mountCenter([])
    expect(document.querySelector('.el-empty')).not.toBeNull()
  })
})
