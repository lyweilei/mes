import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import AttachmentUploader from './AttachmentUploader.vue'

const i18n = createAppI18n()
const t = i18n.global.t

function setup(props: Record<string, unknown> = {}) {
  const api = {
    kernel: {
      getAttachment: vi.fn((id: string) => Promise.resolve({ id, fileName: `${id}.pdf` })),
      getAttachmentDownloadUrl: vi.fn(() =>
        Promise.resolve({ url: 'https://s3/file', expiresAt: '' }),
      ),
    },
  }
  const wrapper = mount(AttachmentUploader, {
    props: { objectCode: 'basedata.material', modelValue: ['a1', 'a2'], ...props },
    global: {
      plugins: [ElementPlus, i18n],
      provide: { [API_CLIENTS]: api as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  return { api, wrapper }
}

const button = (w: ReturnType<typeof mount>, text: string) =>
  w.findAll('button').filter((b) => b.text() === text)

afterEach(() => {
  document.body.innerHTML = ''
})

describe('AttachmentUploader', () => {
  it('已有文件名取 display，缺的向后端查', async () => {
    const { wrapper, api } = setup({ names: ['图纸.dwg'] })
    await flushPromises()
    expect(wrapper.text()).toContain('图纸.dwg')
    expect(wrapper.text()).toContain('a2.pdf')
    expect(api.kernel.getAttachment).toHaveBeenCalledTimes(1)
    expect(api.kernel.getAttachment).toHaveBeenCalledWith('a2')
  })

  it('移除只改值不删附件；只读时没有上传与移除', async () => {
    const { wrapper } = setup({ names: ['a.pdf', 'b.pdf'] })
    await flushPromises()
    await button(wrapper, t('ui.kernel.attachment.remove'))[0]!.trigger('click')
    expect(wrapper.emitted('update:modelValue')![0]).toEqual([['a2']])
    expect(wrapper.emitted('change')).toHaveLength(1)

    const readonly = setup({ names: ['a.pdf', 'b.pdf'], readonly: true })
    await flushPromises()
    expect(button(readonly.wrapper, t('ui.kernel.attachment.remove'))).toHaveLength(0)
    expect(button(readonly.wrapper, t('ui.kernel.attachment.upload'))).toHaveLength(0)
  })

  it('只有图片有预览；下载取一次性地址', async () => {
    const { wrapper, api } = setup({ names: ['a.png', 'b.pdf'] })
    await flushPromises()
    expect(button(wrapper, t('ui.kernel.attachment.preview'))).toHaveLength(1)
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined)
    await button(wrapper, t('ui.kernel.attachment.download'))[1]!.trigger('click')
    await flushPromises()
    expect(api.kernel.getAttachmentDownloadUrl).toHaveBeenCalledWith('a2', false)
    expect(click).toHaveBeenCalled()
    click.mockRestore()
  })

  it('达到最多文件数后上传按钮禁用', async () => {
    const { wrapper } = setup({ names: ['a.pdf', 'b.pdf'], maxCount: 2 })
    await flushPromises()
    expect(
      button(wrapper, t('ui.kernel.attachment.upload'))[0]!.attributes('disabled'),
    ).toBeDefined()
  })
})
