import type { ConfigPackageDto, ConfigPackageListItemDto } from '@mes/api-client'
import { createAppI18n, type OpsApiClients } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus, { ElMessageBox } from 'element-plus'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS } from '@/platform/context'

import ConfigPackagesPage from './ConfigPackagesPage.vue'

const i18n = createAppI18n()

const listItem: ConfigPackageListItemDto = {
  id: 'p1',
  code: 'mold',
  name: '模具行业',
  description: null,
  latestVersion: 2,
  publishedVersion: 1,
  updatedAt: '2026-12-01T08:00:00Z',
}

const detail: ConfigPackageDto = {
  ...listItem,
  versions: [
    {
      version: 2,
      note: null,
      sourceTenantId: 't1',
      sourceTenantName: '企业甲',
      createdAt: '2026-12-01T08:00:00Z',
      sections: [{ code: 'fields', count: 3 }],
      warningCount: 0,
    },
    {
      version: 1,
      note: null,
      sourceTenantId: 't1',
      sourceTenantName: '企业甲',
      createdAt: '2026-11-01T08:00:00Z',
      sections: [{ code: 'fields', count: 2 }],
      warningCount: 1,
    },
  ],
  applications: [],
}

function mountPage() {
  const tenants = {
    listConfigPackages: vi.fn(() => Promise.resolve([listItem])),
    getConfigPackage: vi.fn(() => Promise.resolve(detail)),
    listTenants: vi.fn(() => Promise.resolve({ items: [], total: 0, page: 1, pageSize: 20 })),
    publishConfigPackage: vi.fn((): Promise<ConfigPackageDto> =>
      Promise.resolve({ ...detail, publishedVersion: 2 } satisfies ConfigPackageDto),
    ),
    unpublishConfigPackage: vi.fn(() =>
      Promise.resolve({ ...detail, publishedVersion: null } satisfies ConfigPackageDto),
    ),
    diffConfigPackage: vi.fn(),
    applyConfigPackage: vi.fn(),
    exportConfigPackage: vi.fn(),
    uploadConfigPackage: vi.fn(),
    downloadConfigPackageVersion: vi.fn(),
  }
  const wrapper = mount(ConfigPackagesPage, {
    global: {
      plugins: [ElementPlus, i18n],
      provide: { [API_CLIENTS]: { tenants } as unknown as OpsApiClients },
    },
    attachTo: document.body,
  })
  return { wrapper, tenants }
}

describe('ConfigPackagesPage', () => {
  beforeEach(() => {
    vi.spyOn(ElMessageBox, 'confirm').mockResolvedValue('confirm' as never)
  })
  afterEach(() => {
    vi.restoreAllMocks()
    document.body.innerHTML = ''
  })

  it('加载列表并显示已发布的模板版本', async () => {
    const { wrapper, tenants } = mountPage()
    await flushPromises()

    expect(tenants.listConfigPackages).toHaveBeenCalledWith(undefined)
    expect(wrapper.text()).toContain('模具行业')
    expect(wrapper.text()).toContain('行业模板 v1')
  })

  it('勾选只看行业模板时带上筛选参数', async () => {
    const { wrapper, tenants } = mountPage()
    await flushPromises()

    await wrapper.find('.config-page__templates input').setValue(true)
    await flushPromises()

    expect(tenants.listConfigPackages).toHaveBeenLastCalledWith(true)
  })

  it('打开详情，把最新版本发布为行业模板', async () => {
    const { wrapper, tenants } = mountPage()
    await flushPromises()

    await wrapper.find('.config-page__detail').trigger('click')
    await flushPromises()
    expect(tenants.getConfigPackage).toHaveBeenCalledWith('p1')

    // 已发布 v1 → 只有 v2 显示「发布」按钮
    const publish = document.body.querySelectorAll('.config-detail__publish')
    expect(publish).toHaveLength(1)
    ;(publish[0] as HTMLElement).click()
    await flushPromises()

    expect(tenants.publishConfigPackage).toHaveBeenCalledWith('p1', { version: 2 })
    expect(wrapper.emitted()).toBeDefined()
  })

  it('取消发布需二次确认', async () => {
    const { wrapper, tenants } = mountPage()
    await flushPromises()
    await wrapper.find('.config-page__detail').trigger('click')
    await flushPromises()
    ;(document.body.querySelector('.config-detail__unpublish') as HTMLElement).click()
    await flushPromises()

    expect(ElMessageBox.confirm).toHaveBeenCalled()
    expect(tenants.unpublishConfigPackage).toHaveBeenCalledWith('p1')
  })

  it('发布请求期间关闭抽屉，迟到的响应不覆盖内容', async () => {
    const { wrapper, tenants } = mountPage()
    let resolvePublish: (value: ConfigPackageDto) => void = () => {}
    tenants.publishConfigPackage.mockImplementation(
      () => new Promise<ConfigPackageDto>((resolve) => (resolvePublish = resolve)),
    )
    await flushPromises()
    await wrapper.find('.config-page__detail').trigger('click')
    await flushPromises()

    ;(document.body.querySelector('.config-detail__publish') as HTMLElement).click()
    await flushPromises()
    // 关闭抽屉（请求仍在途）后，响应才返回
    ;(
      wrapper.findComponent({ name: 'ConfigPackageDetailDrawer' }).vm as unknown as {
        $emit: (e: string, v: boolean) => void
      }
    ).$emit('update:modelValue', false)
    await flushPromises()
    resolvePublish({ ...detail, name: '另一个包', publishedVersion: 2 })
    await flushPromises()

    expect(document.body.textContent).not.toContain('另一个包')
  })
})
