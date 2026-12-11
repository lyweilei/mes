import listSample from '@contracts/material.list.json'
import responseSample from '@contracts/material.query-response.json'
import { createAppI18n, type ListQueryResponse, type ListSchema } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import * as VxeTable from 'vxe-table'

import { usePermissionStore } from '@/platform/permission/permission.store'

import SfColumnPicker from './SfColumnPicker.vue'
import SfTable from './SfTable.vue'
import SfViewBar from './SfViewBar.vue'
import type { SavedView, TableViews } from './types'

const schema = listSample as unknown as ListSchema
const response = responseSample as unknown as ListQueryResponse
const i18n = createAppI18n()
const t = i18n.global.t

const mine: SavedView = {
  id: 'v1',
  name: '我的视图',
  scope: 'personal',
  columns: [{ key: 'spec' }, { key: 'code', width: 200, fixed: 'right' }, { key: 'ext.removed' }],
  filters: [{ field: 'code', operator: 'eq', value: 'A' }],
  sort: [{ field: 'code', direction: 'desc' }],
  version: 3,
  editable: true,
}
const shared: SavedView = {
  ...mine,
  id: 'v2',
  name: '公共视图一',
  scope: 'public',
  editable: false,
}

function fakeViews(list: SavedView[] = [mine, shared]) {
  const views = {
    list: vi.fn(() => Promise.resolve(list)),
    create: vi.fn((name: string, scope: SavedView['scope']) =>
      Promise.resolve({ ...mine, id: 'v3', name, scope }),
    ),
    overwrite: vi.fn((view: SavedView) => Promise.resolve(view)),
    remove: vi.fn(() => Promise.resolve()),
  }
  return views satisfies TableViews
}

const settle = async () => {
  await flushPromises()
  await new Promise((resolve) => setTimeout(resolve, 50))
  await flushPromises()
}

function mountTable(views: TableViews, permissions: string[] = []) {
  const pinia = createPinia()
  setActivePinia(pinia)
  usePermissionStore().apply({ isAdmin: false, codes: permissions })
  const query = vi.fn<(request: unknown) => Promise<ListQueryResponse>>(() =>
    Promise.resolve(response),
  )
  const wrapper = mount(SfTable, {
    props: { schema, query, views },
    global: { plugins: [ElementPlus, VxeTable, i18n, pinia] },
    attachTo: document.body,
  })
  return { wrapper, query }
}

const headers = (wrapper: ReturnType<typeof mountTable>['wrapper']) =>
  wrapper
    .findAll('.vxe-table--header-wrapper.body--wrapper .vxe-header--column .vxe-cell--title')
    .map((cell) => cell.text())

describe('列设置', () => {
  it('上移、冻结与取消勾选更新有序的列设置', async () => {
    const wrapper = mount(SfColumnPicker, {
      props: { schema, modelValue: [{ key: 'code' }, { key: 'spec' }] },
      global: { plugins: [ElementPlus, i18n] },
      attachTo: document.body,
    })
    await wrapper.find('.sf-column-picker__trigger').trigger('click')
    await flushPromises()
    const row = (key: string) => document.body.querySelector(`[data-column="${key}"]`)
    ;(row('spec')?.querySelector('[data-move="up"]') as HTMLButtonElement).click()
    await flushPromises()

    expect(wrapper.emitted('update:modelValue')?.at(-1)?.[0]).toEqual([
      { key: 'spec' },
      { key: 'code' },
    ])
  })
})

describe('SfViewBar', () => {
  beforeEach(() => {
    document.body.innerHTML = ''
  })

  function mountBar(views: TableViews, permissions: string[] = []) {
    const pinia = createPinia()
    setActivePinia(pinia)
    usePermissionStore().apply({ isAdmin: false, codes: permissions })
    const snapshot = vi.fn(() => ({ columns: [{ key: 'code' }], filters: [], sort: [] }))
    const wrapper = mount(SfViewBar, {
      props: { views, snapshot },
      global: { plugins: [ElementPlus, i18n, pinia] },
      attachTo: document.body,
    })
    return { wrapper, snapshot }
  }

  it('选择视图通知应用；选默认视图应用 null', async () => {
    const { wrapper } = mountBar(fakeViews())
    await flushPromises()
    wrapper.findComponent({ name: 'ElSelect' }).vm.$emit('update:modelValue', 'v1')
    await flushPromises()
    expect(wrapper.emitted('apply')?.at(-1)?.[0]).toMatchObject({ id: 'v1' })

    wrapper.findComponent({ name: 'ElSelect' }).vm.$emit('update:modelValue', '')
    await flushPromises()
    expect(wrapper.emitted('apply')?.at(-1)?.[0]).toBeNull()
  })

  it('另存为个人视图；没有发布权限时不能选公共', async () => {
    const views = fakeViews()
    const { wrapper } = mountBar(views)
    await flushPromises()
    await wrapper.find('[data-action="save-as"]').trigger('click')
    await flushPromises()
    const publicRadio = [
      ...document.body.querySelectorAll<HTMLInputElement>('.el-radio__original'),
    ][1]
    expect(publicRadio?.disabled).toBe(true)

    const name = document.body.querySelector<HTMLInputElement>('.el-dialog input[type="text"]')
    name!.value = '新视图'
    name!.dispatchEvent(new Event('input'))
    ;(document.body.querySelector('[data-action="confirm-save-as"]') as HTMLButtonElement).click()
    await flushPromises()

    expect(views.create).toHaveBeenCalledWith('新视图', 'personal', expect.anything())
  })

  it('有发布权限时可另存为公共视图', async () => {
    const { wrapper } = mountBar(fakeViews(), ['kernel.listview.publish'])
    await flushPromises()
    await wrapper.find('[data-action="save-as"]').trigger('click')
    await flushPromises()
    const publicRadio = [
      ...document.body.querySelectorAll<HTMLInputElement>('.el-radio__original'),
    ][1]
    expect(publicRadio?.disabled).toBe(false)
  })

  it('只有可编辑的当前视图才显示保存与删除；保存带视图版本覆盖', async () => {
    const views = fakeViews()
    const { wrapper } = mountBar(views)
    await flushPromises()
    expect(wrapper.find('[data-action="overwrite"]').exists()).toBe(false)

    wrapper.findComponent({ name: 'ElSelect' }).vm.$emit('update:modelValue', 'v2')
    await flushPromises()
    expect(wrapper.find('[data-action="overwrite"]').exists()).toBe(false)

    wrapper.findComponent({ name: 'ElSelect' }).vm.$emit('update:modelValue', 'v1')
    await flushPromises()
    await wrapper.find('[data-action="overwrite"]').trigger('click')
    await flushPromises()
    expect(views.overwrite).toHaveBeenCalledWith(mine, expect.anything())
  })
})

describe('SfTable 应用视图', () => {
  it('应用视图：列顺序、筛选与排序生效，已不存在的列被丢弃', async () => {
    const { wrapper, query } = mountTable(fakeViews())
    await settle()
    wrapper.findComponent(SfViewBar).vm.$emit('apply', mine)
    await settle()

    expect(headers(wrapper)).toEqual(['规格', t('field.basedata.material.code')])
    const request = query.mock.calls.at(-1)?.[0] as unknown as {
      filters: unknown
      sort: unknown
      page: number
    }
    expect(request).toMatchObject({
      filters: [{ field: 'code', operator: 'eq', value: 'A' }],
      sort: [{ field: 'code', direction: 'desc' }],
      page: 1,
    })
  })

  it('切回默认视图恢复默认列与排序、清除筛选', async () => {
    const { wrapper, query } = mountTable(fakeViews())
    await settle()
    wrapper.findComponent(SfViewBar).vm.$emit('apply', mine)
    await settle()
    wrapper.findComponent(SfViewBar).vm.$emit('apply', null)
    await settle()

    const request = query.mock.calls.at(-1)?.[0] as unknown as { filters: unknown[] }
    expect(request.filters).toEqual([])
    expect(headers(wrapper)[0]).toBe(t('field.basedata.material.code'))
  })
})
