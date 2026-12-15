import { createAppI18n, type FormSchema, type RecordData } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import ProcessFormDialog from './ProcessFormDialog.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const schema: FormSchema = {
  schemaVersion: '1.1',
  objectCode: 'basedata.process',
  formCode: 'basedata.process.default',
  mode: 'edit',
  revision: 'r1',
  columns: 1,
  fields: [
    {
      key: 'name',
      type: 'text',
      source: 'system',
      labelKey: 'field.basedata.process.name',
      required: true,
      rules: { maxLength: 100 },
    },
  ],
  groups: [{ code: 'basic', titleKey: 'ui.basedata.process.group.basic', fields: ['name'] }],
  details: [
    {
      key: 'reportUsers',
      objectCode: 'basedata.process_report_user',
      titleKey: 'ui.basedata.process.tab.report_users',
      fields: [
        {
          key: 'userId',
          type: 'reference',
          source: 'system',
          labelKey: 'field.basedata.process_report_user.user_id',
          reference: { objectCode: 'basedata.user', lookupUrl: '/x' },
        },
      ],
    },
    {
      key: 'defectItems',
      objectCode: 'basedata.process_defect_item',
      titleKey: 'ui.basedata.process.tab.defect_items',
      fields: [
        {
          key: 'defectItemId',
          type: 'reference',
          source: 'system',
          labelKey: 'field.basedata.process_defect_item.defect_item_id',
          reference: { objectCode: 'basedata.defect_item', lookupUrl: '/y' },
        },
      ],
    },
  ],
} as unknown as FormSchema

const record = (users: boolean): RecordData =>
  ({
    id: 'p1',
    version: 3,
    values: {
      name: '车削',
      reportUsers: users ? [{ id: 'ru1', userId: 'u1' }] : [],
      defectItems: [{ id: 'di1', defectItemId: 'd1' }],
    },
    display: {},
    detailDisplay: { defectItems: { di1: { defectItemId: 'D01 划伤' } } },
    detailAttrs: { defectItems: { di1: { defectItemId: { isEnabled: false } } } },
  }) as unknown as RecordData

function fakeApi(data: RecordData) {
  return {
    kernel: { getFormSchema: vi.fn(() => Promise.resolve(schema)) },
    basedata: {
      getProcess: vi.fn(() => Promise.resolve(data)),
      createProcess: vi.fn(() => Promise.resolve(data)),
      updateProcess: vi.fn(() => Promise.resolve(data)),
      lookupProcessReportUsers: vi.fn(() =>
        Promise.resolve({ items: [{ id: 'u2', label: '李四' }], total: 1, page: 1, pageSize: 20 }),
      ),
      lookupDefectItems: vi.fn(),
    },
  }
}

const settle = async () => {
  await flushPromises()
  await new Promise((resolve) => setTimeout(resolve, 150))
  await flushPromises()
}

function mountDialog(recordId: string | null, api: ReturnType<typeof fakeApi>) {
  const wrapper = mount(ProcessFormDialog, {
    props: {
      recordId,
      open: true,
      'onUpdate:open': (value: boolean) => wrapper.setProps({ open: value }),
    },
    global: {
      plugins: [ElementPlus, i18n],
      provide: { [API_CLIENTS]: api as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  return wrapper
}

const save = async () => {
  const button = [...document.body.querySelectorAll('button')].find(
    (b) => b.textContent?.trim() === t('common.action.save'),
  )!
  button.click()
  await settle()
}

afterEach(() => {
  document.body.innerHTML = ''
  vi.restoreAllMocks()
})

describe('ProcessFormDialog', () => {
  it('没有报工用户行即「所有用户」；已选停用的不良品项保留并标注', async () => {
    mountDialog('p1', fakeApi(record(false)))
    await settle()
    const text = document.body.textContent ?? ''
    expect(text).toContain(t('ui.basedata.process.report_users_all'))
    expect(text).toContain(t('ui.basedata.process.pick_disabled', { label: 'D01 划伤' }))
    // 子表不再由 SfForm 渲染成表格
    expect(document.body.querySelector('.sf-detail')).toBeNull()
  })

  it('保存：选「所有用户」不提交报工用户行；不良品项未改动时沿用原行 id', async () => {
    const api = fakeApi(record(true))
    mountDialog('p1', api)
    await settle()
    // 原本指定了用户，切回「所有用户」
    const all = [...document.body.querySelectorAll('.el-radio')].find((r) =>
      r.textContent?.includes(t('ui.basedata.process.report_users_all')),
    ) as HTMLElement
    all.click()
    await settle()
    await save()
    expect(api.basedata.updateProcess).toHaveBeenCalledTimes(1)
    const [id, request] = (api.basedata.updateProcess.mock.calls[0] ?? []) as unknown as [
      string,
      { version: number; values: Record<string, unknown> },
    ]
    expect(id).toBe('p1')
    expect(request.version).toBe(3)
    expect(request.values.reportUsers).toEqual([])
    expect(request.values.defectItems).toEqual([{ id: 'di1', defectItemId: 'd1' }])
    expect(request.values.name).toBe('车削')
  })

  it('指定用户但一个都没选时不提交，提示必填', async () => {
    const api = fakeApi(record(false))
    mountDialog('p1', api)
    await settle()
    const specified = [...document.body.querySelectorAll('.el-radio')].find((r) =>
      r.textContent?.includes(t('ui.basedata.process.report_users_specified')),
    ) as HTMLElement
    specified.click()
    await settle()
    await save()
    expect(api.basedata.updateProcess).not.toHaveBeenCalled()
    expect(document.body.textContent).toContain(t('validation.required'))
  })

  it('报工用户列被字段权限隐藏时：不显示该控件，保存不提交该子表（避免被当成全部取消）', async () => {
    const hidden = {
      ...schema,
      details: [{ ...schema.details![0]!, fields: [] }, schema.details![1]!],
    } as FormSchema
    const api = fakeApi(record(false))
    api.kernel.getFormSchema.mockResolvedValue(hidden)
    mountDialog('p1', api)
    await settle()
    expect(document.body.textContent).not.toContain(t('ui.basedata.process.report_users_all'))
    await save()
    const [, request] = (api.basedata.updateProcess.mock.calls[0] ?? []) as unknown as [
      string,
      { values: Record<string, unknown> },
    ]
    expect('reportUsers' in request.values).toBe(false)
    expect(request.values.defectItems).toEqual([{ id: 'di1', defectItemId: 'd1' }])
  })

  it('目标列只读时：显示已选项但不可改，保存不提交该子表', async () => {
    const readonlyColumn = {
      ...schema,
      details: [
        schema.details![0]!,
        {
          ...schema.details![1]!,
          fields: schema.details![1]!.fields.map((column) => ({ ...column, readonly: true })),
        },
      ],
    } as FormSchema
    const api = fakeApi(record(false))
    api.kernel.getFormSchema.mockResolvedValue(readonlyColumn)
    mountDialog('p1', api)
    await settle()
    // 不良品项多选被禁用，已选项仍显示
    expect(document.body.querySelectorAll('.el-select__wrapper.is-disabled')).toHaveLength(1)
    expect(document.body.textContent).toContain(
      t('ui.basedata.process.pick_disabled', { label: 'D01 划伤' }),
    )
    await save()
    const [, request] = (api.basedata.updateProcess.mock.calls[0] ?? []) as unknown as [
      string,
      { values: Record<string, unknown> },
    ]
    expect('defectItems' in request.values).toBe(false)
    expect(request.values.reportUsers).toEqual([])
  })
})
