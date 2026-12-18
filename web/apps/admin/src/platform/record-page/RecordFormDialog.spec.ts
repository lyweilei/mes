import {
  createAppI18n,
  type FormSchema,
  type RecordData,
  type SaveRecordRequest,
} from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import RecordFormDialog from './RecordFormDialog.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const schema: FormSchema = {
  schemaVersion: '1.2',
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
      layout: 'picker',
      pickerColumn: 'userId',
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
      layout: 'picker',
      pickerColumn: 'defectItemId',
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
      reportUsers: users ? [{ id: 'ru1', userId: '01930000-0000-7000-8000-0000000000a1' }] : [],
      defectItems: [{ id: 'di1', defectItemId: '01930000-0000-7000-8000-0000000000b1' }],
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
  const basedata = api.basedata as unknown as Record<
    string,
    (...args: unknown[]) => Promise<RecordData>
  >
  const wrapper = mount(RecordFormDialog, {
    props: {
      objectCode: 'basedata.process',
      textPrefix: 'ui.basedata.process',
      source: {
        query: vi.fn(),
        get: (id: string) => basedata.getProcess!(id),
        create: (request: SaveRecordRequest) => basedata.createProcess!(request),
        update: (id: string, request: SaveRecordRequest) => basedata.updateProcess!(id, request),
        remove: vi.fn(),
      },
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

describe('RecordFormDialog（以工序配置为例，含选择器子表）', () => {
  it('子表由选择器渲染：已选项回显，已停用的标注', async () => {
    mountDialog('p1', fakeApi(record(true)))
    await settle()
    const text = document.body.textContent ?? ''
    expect(text).toContain(t('ui.basedata.process.tab.report_users'))
    expect(text).toContain(t('ui.kernel.schema_form.picker_disabled', { label: 'D01 划伤' }))
    expect(document.body.querySelector('.sf-detail')).toBeNull()
  })

  it('保存：未改动的选择沿用原行 id', async () => {
    const api = fakeApi(record(true))
    mountDialog('p1', api)
    await settle()
    await save()
    expect(api.basedata.updateProcess).toHaveBeenCalledTimes(1)
    const [id, request] = (api.basedata.updateProcess.mock.calls[0] ?? []) as unknown as [
      string,
      { version: number; values: Record<string, unknown> },
    ]
    expect(id).toBe('p1')
    expect(request.version).toBe(3)
    expect(request.values.reportUsers).toEqual([
      { id: 'ru1', userId: '01930000-0000-7000-8000-0000000000a1' },
    ])
    expect(request.values.defectItems).toEqual([
      { id: 'di1', defectItemId: '01930000-0000-7000-8000-0000000000b1' },
    ])
    expect(request.values.name).toBe('车削')
  })

  it('选择列被字段权限移除时：服务端不下发该子表，不渲染也不提交', async () => {
    const removed = { ...schema, details: [schema.details![1]!] } as FormSchema
    const api = fakeApi(record(false))
    api.kernel.getFormSchema.mockResolvedValue(removed)
    mountDialog('p1', api)
    await settle()
    expect(document.body.textContent).not.toContain(t('ui.basedata.process.tab.report_users'))
    await save()
    const [, request] = (api.basedata.updateProcess.mock.calls[0] ?? []) as unknown as [
      string,
      { values: Record<string, unknown> },
    ]
    expect('reportUsers' in request.values).toBe(false)
    expect(request.values.defectItems).toEqual([
      { id: 'di1', defectItemId: '01930000-0000-7000-8000-0000000000b1' },
    ])
  })

  it('选择列 hidden 时：不渲染该选择器，保存不提交该子表', async () => {
    const hidden = {
      ...schema,
      details: [
        {
          ...schema.details![0]!,
          fields: schema.details![0]!.fields.map((column) => ({ ...column, hidden: true })),
        },
        schema.details![1]!,
      ],
    } as FormSchema
    const api = fakeApi(record(false))
    api.kernel.getFormSchema.mockResolvedValue(hidden)
    mountDialog('p1', api)
    await settle()
    expect(document.body.textContent).not.toContain(t('ui.basedata.process.tab.report_users'))
    await save()
    const [, request] = (api.basedata.updateProcess.mock.calls[0] ?? []) as unknown as [
      string,
      { values: Record<string, unknown> },
    ]
    expect('reportUsers' in request.values).toBe(false)
  })

  it('选择列只读时：显示已选项但不可改，保存不提交该子表', async () => {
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
    expect(document.body.querySelectorAll('.el-select__wrapper.is-disabled')).toHaveLength(1)
    expect(document.body.textContent).toContain(
      t('ui.kernel.schema_form.picker_disabled', { label: 'D01 划伤' }),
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
