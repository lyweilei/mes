import type { AuditLogDto } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import RecordChangeLog from './RecordChangeLog.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const log: AuditLogDto = {
  id: 'l1',
  occurredAt: '2026-12-11T08:00:00Z',
  userId: 'u1',
  category: 'data',
  action: 'update',
  objectCode: 'basedata.material',
  recordId: 'r1',
  recordLabel: 'M-001',
  changes: [
    { field: 'name', old: '旧名', new: '新名' },
    { field: 'ext.color', old: null, new: true },
  ],
}

function setup(items: AuditLogDto[] = [log]) {
  const api = {
    lookup: vi.fn(async () => ({ items: [{ id: 'uom2', label: '箱' }] })),
    kernel: {
      getRecordAuditLogs: vi.fn(() =>
        Promise.resolve({ items, total: items.length, page: 1, pageSize: 20 }),
      ),
      listFields: vi.fn(() =>
        Promise.resolve([
          { key: 'name', source: 'system', type: 'text', labelKey: 'field.basedata.material.name' },
          { key: 'ext.color', source: 'custom', type: 'boolean', label: '颜色' },
          {
            key: 'materialType',
            type: 'select',
            options: ['purchased', 'self_made'].map((value) => ({
              value,
              labelKey: 'enum.basedata.material_type.' + value,
            })),
          },
          {
            key: 'status',
            type: 'select',
            options: [{ value: 'active', labelKey: 'enum.basedata.material_status.active' }],
          },
          {
            key: 'ext.tags',
            type: 'multiSelect',
            options: [
              { value: 'a', label: '红色' },
              { value: 'b', label: '蓝色', disabled: true },
            ],
          },
          {
            key: 'uomId',
            type: 'reference',
            reference: { objectCode: 'basedata.unit', lookupUrl: '/api/basedata/units/lookup' },
          },
          {
            key: 'ext.units',
            type: 'multiReference',
            reference: { objectCode: 'basedata.unit', lookupUrl: '/api/basedata/units/lookup' },
          },
        ]),
      ),
    },
    basedata: {
      getUnit: vi.fn(async (id: string) => {
        if (id === 'uom1') return { values: { name: '个' } }
        throw new Error('missing')
      }),
      getUserNames: vi.fn(() => Promise.resolve({ items: [{ id: 'u1', name: '张三' }] })),
    },
  }
  const wrapper = mount(RecordChangeLog, {
    props: { objectCode: 'basedata.material', recordId: 'r1' },
    global: {
      plugins: [ElementPlus, i18n],
      provide: { [API_CLIENTS]: api as unknown as ApiClients },
    },
  })
  return { api, wrapper }
}

describe('RecordChangeLog', () => {
  it('物料隐藏新增事件，保留修改，不影响其他记录', async () => {
    const { wrapper } = setup([{ ...log, id: 'create', action: 'create' }, log])
    await flushPromises()
    expect(wrapper.findAll('.el-timeline-item')).toHaveLength(2)
    await wrapper.setProps({ hideCreate: true })
    await flushPromises()
    expect(wrapper.findAll('.el-timeline-item')).toHaveLength(1)
    expect(wrapper.text()).toContain(t('enum.kernel.audit_action.update'))
    expect(wrapper.text()).not.toContain(t('enum.kernel.audit_action.create'))
  })
  it('新旧值按名称展示，复用引用查询，并处理停用及已删除记录', async () => {
    const changes = [
      { field: 'materialType', old: 'purchased', new: 'self_made' },
      { field: 'status', new: 'active' },
      { field: 'uomId', old: 'uom1', new: 'uom2' },
      { field: 'ext.tags', new: ['a', 'b'] },
      { field: 'ext.units', new: ['uom2', 'uom1', 'gone'] },
      { field: 'categoryId', new: 'legacy-id' },
    ]
    const { wrapper, api } = setup([{ ...log, changes }])
    await flushPromises()
    const text = wrapper.text()
    expect(text).toContain('外购件→自制件')
    expect(text).toContain('启用')
    expect(text).toContain('个→箱')
    expect(text).toContain('红色、蓝色')
    expect(text).toContain('箱、个、名称不可用')
    expect(text).toContain('物料分类')
    expect(text).not.toMatch(/legacy-id|purchased|self_made|uom1|uom2|gone/)
    expect(api.lookup).toHaveBeenCalledTimes(1)
    expect(api.basedata.getUnit).toHaveBeenCalledTimes(2)
    expect(changes[0]?.old).toBe('purchased')
  })
  it('显示操作人、动作与字段变化（字段名、旧值 → 新值）', async () => {
    const { api, wrapper } = setup()
    await flushPromises()
    const text = wrapper.text()

    expect(api.kernel.getRecordAuditLogs).toHaveBeenCalledWith('basedata.material', 'r1', 1, 20)
    expect(text).toContain('张三')
    expect(text).toContain(t('enum.kernel.audit_action.update'))
    expect(text).toContain(t('field.basedata.material.name'))
    expect(text).toContain('旧名')
    expect(text).toContain('新名')
    expect(text).toContain('颜色')
    expect(text).toContain(t('common.value.yes'))
  })

  it('没有记录时显示空状态；取不到操作人显示未知用户', async () => {
    const empty = setup([])
    await flushPromises()
    expect(empty.wrapper.text()).toContain(t('ui.kernel.audit.empty'))

    const unknown = setup()
    unknown.api.basedata.getUserNames.mockResolvedValue({ items: [] })
    await flushPromises()
    // 第二个组件已在 setup 内发起请求，需要等待其完成
    await new Promise((resolve) => setTimeout(resolve, 0))
    await flushPromises()
    expect(unknown.wrapper.text()).toContain(t('ui.kernel.audit.unknown_user'))
  })
})
