import type { FieldDefinitionDto, ProblemDetails } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import FieldManagePage from './FieldManagePage.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const systemField: FieldDefinitionDto = {
  key: 'code',
  source: 'system',
  type: 'text',
  labelKey: 'field.basedata.material.code',
  required: true,
  filterable: true,
  listVisible: true,
  exportable: true,
}

const customField: FieldDefinitionDto = {
  key: 'ext.customer_part_no',
  source: 'custom',
  type: 'text',
  label: '客户料号',
  required: false,
  filterable: false,
  listVisible: true,
  exportable: true,
  version: 7,
}

function problem(patch: Partial<ProblemDetails>): ProblemDetails {
  return {
    status: 400,
    code: 'common.validation.failed',
    messageKey: 'error.common.validation.failed',
    traceId: 'trace-1',
    ...patch,
  }
}

function fakeApi() {
  return {
    kernel: {
      listBusinessObjects: vi.fn(() =>
        Promise.resolve([{ code: 'basedata.material' }, { code: 'basedata.unit' }]),
      ),
      listFields: vi.fn(() => Promise.resolve([systemField, customField])),
      getField: vi.fn(() =>
        Promise.resolve({ ...customField, label: '客户料号（新）', version: 8 }),
      ),
      createCustomField: vi.fn((_: string, body: { code?: string | null }) =>
        Promise.resolve({ ...customField, key: `ext.${body.code}` }),
      ),
      updateField: vi.fn(() => Promise.resolve(customField)),
      deleteCustomField: vi.fn(() => Promise.resolve()),
    },
  }
}

function mountPage(api = fakeApi()) {
  const wrapper = mount(FieldManagePage, {
    global: {
      plugins: [ElementPlus, i18n],
      provide: { [API_CLIENTS]: api as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  return { wrapper, api }
}

// el-form-item 的错误提示有防抖（约 100ms），等待要更长
const settle = async () => {
  await flushPromises()
  await new Promise((resolve) => setTimeout(resolve, 150))
  await flushPromises()
}

function clickButton(text: string, root: ParentNode = document.body) {
  const button = [...root.querySelectorAll('button')].find((b) => b.textContent?.trim() === text)
  if (!button) {
    throw new Error(`button ${text} not found`)
  }
  button.click()
}

const dialog = () => document.body.querySelector<HTMLElement>('.el-dialog')!

/** 对话框里按标签找输入框 */
function input(label: string): HTMLInputElement {
  const item = [...dialog().querySelectorAll('.el-form-item')].find(
    (el) => el.querySelector('.el-form-item__label')?.textContent?.trim() === label,
  )
  const control = item?.querySelector<HTMLInputElement>('input')
  if (!control) {
    throw new Error(`input ${label} not found`)
  }
  return control
}

async function type(label: string, value: string) {
  const control = input(label)
  control.value = value
  control.dispatchEvent(new Event('input'))
  await flushPromises()
}

function checkbox(text: string): HTMLInputElement {
  const box = [...dialog().querySelectorAll('.el-checkbox')].find(
    (el) => el.textContent?.trim() === text,
  )
  return box!.querySelector('input')!
}

afterEach(() => {
  document.body.innerHTML = ''
  vi.restoreAllMocks()
})

describe('FieldManagePage', () => {
  it('取业务对象清单，默认第一个对象，列出预置与自定义字段', async () => {
    const { wrapper, api } = mountPage()
    await settle()
    expect(api.kernel.listFields).toHaveBeenCalledWith('basedata.material')
    const text = wrapper.text()
    expect(text).toContain(t('field.basedata.material.code'))
    expect(text).toContain('客户料号')
    expect(text).toContain(t('enum.kernel.field_source.system'))
    expect(text).toContain(t('enum.kernel.field_type.text'))
    // 只有自定义字段可修改、删除
    const rows = wrapper.findAll('.el-table__body-wrapper tr')
    expect(rows[0]!.text()).not.toContain(t('common.action.edit'))
  })

  it('加载失败时显示重试', async () => {
    const api = fakeApi()
    api.kernel.listFields.mockRejectedValueOnce(new TypeError('Failed to fetch'))
    const { wrapper } = mountPage(api)
    await settle()
    expect(wrapper.text()).toContain(t('ui.kernel.field_manage.load_failed'))
    await wrapper.find('.el-result button').trigger('click')
    await settle()
    expect(api.kernel.listFields).toHaveBeenCalledTimes(2)
    expect(wrapper.text()).toContain('客户料号')
  })

  it('新增可筛选的字段：提交新增请求后刷新字段清单', async () => {
    const { api } = mountPage()
    await settle()
    clickButton(t('ui.kernel.field_manage.action.create'))
    await settle()
    await type(t('ui.kernel.field_manage.form.code'), 'customer_part_no')
    await type(t('ui.kernel.field_manage.form.name'), '客户料号')
    checkbox(t('ui.kernel.field_manage.form.filterable')).click()
    await flushPromises()
    clickButton(t('common.action.save'), dialog())
    await settle()
    expect(api.kernel.createCustomField).toHaveBeenCalledWith(
      'basedata.material',
      expect.objectContaining({
        code: 'customer_part_no',
        type: 'text',
        name: '客户料号',
        filterable: true,
      }),
    )
    expect(api.kernel.listFields).toHaveBeenCalledTimes(2)
  })

  it('前端校验不通过时不提交，错误显示在输入项下', async () => {
    const { api } = mountPage()
    await settle()
    clickButton(t('ui.kernel.field_manage.action.create'))
    await settle()
    await type(t('ui.kernel.field_manage.form.code'), 'Bad Code')
    clickButton(t('common.action.save'), dialog())
    await settle()
    expect(api.kernel.createCustomField).not.toHaveBeenCalled()
    expect(dialog().textContent).toContain(t('validation.pattern'))
    expect(dialog().textContent).toContain(t('validation.required'))
  })

  it('后端字段级错误按路径回填', async () => {
    const api = fakeApi()
    api.kernel.createCustomField.mockRejectedValueOnce(
      problem({
        status: 422,
        code: 'kernel.field.code_duplicated',
        messageKey: 'error.kernel.field.code_duplicated',
        args: { code: 'dup' },
        errors: [
          {
            field: 'code',
            code: 'kernel.field.code_duplicated',
            messageKey: 'error.kernel.field.code_duplicated',
            args: { code: 'dup' },
          },
        ],
      }),
    )
    mountPage(api)
    await settle()
    clickButton(t('ui.kernel.field_manage.action.create'))
    await settle()
    await type(t('ui.kernel.field_manage.form.code'), 'dup')
    await type(t('ui.kernel.field_manage.form.name'), '重复')
    clickButton(t('common.action.save'), dialog())
    await settle()
    const message = t('error.kernel.field.code_duplicated', { code: 'dup' })
    expect(dialog().querySelector('.el-form-item__error')?.textContent).toContain(message)
  })

  it('修改：编码与类型只读，提交带回版本', async () => {
    const { api } = mountPage()
    await settle()
    clickButton(t('common.action.edit'))
    await settle()
    expect(input(t('ui.kernel.field_manage.form.code')).disabled).toBe(true)
    expect(input(t('ui.kernel.field_manage.form.code')).value).toBe('customer_part_no')
    checkbox(t('ui.kernel.field_manage.form.filterable')).click()
    await flushPromises()
    clickButton(t('common.action.save'), dialog())
    await settle()
    expect(api.kernel.updateField).toHaveBeenCalledWith(
      'basedata.material',
      'ext.customer_part_no',
      expect.objectContaining({ version: 7, type: 'text', filterable: true }),
    )
  })

  it('修改冲突：确认后重新加载字段定义', async () => {
    const api = fakeApi()
    api.kernel.updateField.mockRejectedValueOnce(
      problem({
        status: 409,
        code: 'common.concurrency.conflict',
        messageKey: 'error.common.concurrency.conflict',
      }),
    )
    mountPage(api)
    await settle()
    clickButton(t('common.action.edit'))
    await settle()
    clickButton(t('common.action.save'), dialog())
    await settle()
    clickButton(t('common.action.reload'), document.body.querySelector('.el-message-box')!)
    await settle()
    expect(api.kernel.getField).toHaveBeenCalledWith('basedata.material', 'ext.customer_part_no')
    expect(input(t('ui.kernel.field_manage.form.name')).value).toBe('客户料号（新）')
  })

  it('删除：确认后调用删除接口并刷新', async () => {
    const { api } = mountPage()
    await settle()
    clickButton(t('common.action.delete'))
    await settle()
    const box = document.body.querySelector('.el-message-box')!
    expect(box.textContent).toContain(
      t('ui.kernel.field_manage.delete_confirm', { name: '客户料号' }),
    )
    clickButton(t('common.action.delete'), box)
    await settle()
    expect(api.kernel.deleteCustomField).toHaveBeenCalledWith(
      'basedata.material',
      'ext.customer_part_no',
    )
    expect(api.kernel.listFields).toHaveBeenCalledTimes(2)
  })
})
