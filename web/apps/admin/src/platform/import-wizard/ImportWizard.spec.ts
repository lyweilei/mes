import type { JobTaskDto } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import ImportWizard from './ImportWizard.vue'
import { canCommit, parseImportResult } from './import-result'

const i18n = createAppI18n()

const job = (patch: Partial<JobTaskDto>): JobTaskDto => ({
  id: 't1',
  type: 'import',
  titleKey: '',
  titleArgs: {},
  status: 'succeeded',
  processed: 3,
  total: 3,
  cancelRequested: false,
  createdAt: '2026-12-17T08:00:00Z',
  ...patch,
})
const summary = (patch: Record<string, unknown>): string =>
  JSON.stringify({
    objectCode: 'basedata.material',
    mode: 'partial',
    dryRun: true,
    total: 3,
    succeeded: 2,
    failed: 1,
    committed: false,
    ...patch,
  })

describe('import-result', () => {
  it('解析结果摘要，格式不对返回 null', () => {
    expect(parseImportResult({ result: summary({}) })?.succeeded).toBe(2)
    expect(parseImportResult({ result: 'x' })).toBeNull()
    expect(parseImportResult({ result: null })).toBeNull()
  })

  it('整批要求无失败行，部分要求至少一行通过', () => {
    const r = parseImportResult({ result: summary({}) })!
    expect(canCommit(r, 'all')).toBe(false)
    expect(canCommit(r, 'partial')).toBe(true)
    expect(canCommit({ ...r, failed: 0, succeeded: 3 }, 'all')).toBe(true)
  })
})

describe('ImportWizard', () => {
  beforeEach(() => vi.useFakeTimers())
  afterEach(() => {
    vi.useRealTimers()
    document.body.innerHTML = ''
  })

  async function setup(jobs: JobTaskDto[]) {
    const queue = [...jobs]
    const kernel = {
      importObject: vi.fn(() => Promise.resolve({ taskId: 't1' })),
      getJob: vi.fn(() => Promise.resolve(queue.length > 1 ? queue.shift()! : queue[0]!)),
      getJobDownload: vi.fn(),
      downloadImportTemplate: vi.fn(),
    }
    const wrapper = mount(ImportWizard, {
      props: { open: true, objectCode: 'basedata.material' },
      global: {
        plugins: [ElementPlus, i18n],
        provide: { [API_CLIENTS as symbol]: { kernel } as unknown as ApiClients },
      },
      attachTo: document.body,
    })
    await flushPromises()
    return { kernel, wrapper }
  }

  async function pickFile(wrapper: Awaited<ReturnType<typeof setup>>['wrapper']): Promise<void> {
    const input = document.body.querySelector<HTMLInputElement>('input[type=file]')!
    const file = new File(['x'], 'm.xlsx')
    Object.defineProperty(input, 'files', { value: [file], configurable: true })
    input.dispatchEvent(new Event('change'))
    await flushPromises()
    await wrapper.vm.$nextTick()
  }

  const button = (text: string): HTMLButtonElement | undefined =>
    [...document.body.querySelectorAll('button')].find((b) => b.textContent?.includes(text))

  it('未选文件时试导入不可点；试导入完成后可正式导入并通知', async () => {
    const dry = job({ result: summary({}), hasResultFile: true })
    const real = job({
      result: summary({ dryRun: false, committed: true, failed: 0, succeeded: 3 }),
    })
    const { kernel, wrapper } = await setup([job({ status: 'running', total: 0 }), dry])
    expect(button('试导入')!.disabled).toBe(true)

    await pickFile(wrapper)
    button('试导入')!.click()
    await flushPromises()
    expect(kernel.importObject).toHaveBeenCalledWith(
      'basedata.material',
      expect.objectContaining({ fileName: 'm.xlsx' }),
      'partial',
      true,
    )

    await vi.advanceTimersByTimeAsync(1500)
    await vi.advanceTimersByTimeAsync(1500)
    await flushPromises()
    expect(document.body.textContent).toContain('试导入完成')
    expect(button('下载错误回执')).toBeTruthy()

    kernel.getJob.mockResolvedValue(real)
    button('正式导入')!.click()
    await flushPromises()
    expect(kernel.importObject).toHaveBeenLastCalledWith(
      'basedata.material',
      expect.anything(),
      'partial',
      false,
    )
    await vi.advanceTimersByTimeAsync(1500)
    await flushPromises()
    expect(wrapper.emitted('imported')).toHaveLength(1)
    expect(document.body.textContent).toContain('导入完成')
  })

  it('任务失败时显示原因，可重新选择文件', async () => {
    const { wrapper } = await setup([
      job({ status: 'failed', errorKey: 'error.kernel.import.no_rows' }),
    ])
    await pickFile(wrapper)
    button('试导入')!.click()
    await flushPromises()
    await vi.advanceTimersByTimeAsync(1500)
    await flushPromises()
    expect(document.body.textContent).toContain('文件中没有数据行')
    button('重新选择文件')!.click()
    await flushPromises()
    expect(button('试导入')).toBeTruthy()
  })

  it('关闭后重新打开可再次选择文件', async () => {
    const { wrapper } = await setup([job({})])
    await pickFile(wrapper)
    expect(button('试导入')!.disabled).toBe(false)
    await wrapper.setProps({ open: false })
    await wrapper.setProps({ open: true })
    await flushPromises()
    expect(button('试导入')!.disabled).toBe(true)
    await pickFile(wrapper)
    expect(button('试导入')!.disabled).toBe(false)
  })
})
