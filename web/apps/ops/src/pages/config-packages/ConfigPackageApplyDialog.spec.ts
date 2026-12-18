import type { ConfigDiffDto, ConfigPackageDto } from '@mes/api-client'
import { createAppI18n, type OpsApiClients } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS } from '@/platform/context'

import ConfigPackageApplyDialog from './ConfigPackageApplyDialog.vue'

const i18n = createAppI18n()

const pkg = { id: 'p1', code: 'mold', name: '模具行业' } as ConfigPackageDto

const diff: ConfigDiffDto = {
  digest: 'abc',
  added: 1,
  changed: 0,
  unchanged: 0,
  sections: [
    {
      code: 'fields',
      added: 1,
      changed: 0,
      unchanged: 0,
      items: [{ key: 'k', label: '颜色', status: 'added', warnings: [] }],
    },
  ],
}

function mountDialog(apply = vi.fn()) {
  const tenants = {
    listTenants: vi.fn(() =>
      Promise.resolve({
        items: [{ id: 't1', name: '企业甲' }],
        total: 1,
        page: 1,
        pageSize: 20,
      }),
    ),
    diffConfigPackage: vi.fn(() => Promise.resolve(diff)),
    applyConfigPackage: apply,
  }
  const wrapper = mount(ConfigPackageApplyDialog, {
    props: { modelValue: true, pkg, version: 2 },
    global: {
      plugins: [ElementPlus, i18n],
      provide: { [API_CLIENTS]: { tenants } as unknown as OpsApiClients },
    },
    attachTo: document.body,
  })
  return { wrapper, tenants }
}

describe('ConfigPackageApplyDialog', () => {
  afterEach(() => {
    vi.restoreAllMocks()
    document.body.innerHTML = ''
  })

  it('未预览前不能确认导入', async () => {
    mountDialog()
    await flushPromises()

    const confirm = document.body.querySelector('.config-apply__confirm') as HTMLButtonElement
    expect(confirm.disabled).toBe(true)
  })

  it('预览后带摘要确认导入并显示结果', async () => {
    const apply = vi.fn(() =>
      Promise.resolve({
        created: 1,
        updated: 0,
        sections: [
          {
            code: 'fields',
            created: 1,
            updated: 0,
            warnings: [{ key: 'k', messageKey: 'ui.ops.config_package.warning.role_missing' }],
          },
        ],
      }),
    )
    const { wrapper, tenants } = mountDialog(apply)
    await flushPromises()
    // 直接设置目标租户（下拉选择由 Element Plus 保证）
    ;(wrapper.vm as unknown as { $: { setupState: { tenantId: string } } }).$.setupState.tenantId =
      't1'
    await flushPromises()
    ;(document.body.querySelector('.config-apply__preview') as HTMLElement).click()
    await flushPromises()
    expect(tenants.diffConfigPackage).toHaveBeenCalledWith('p1', 2, { tenantId: 't1' })
    expect(document.body.textContent).toContain('颜色')
    ;(document.body.querySelector('.config-apply__confirm') as HTMLElement).click()
    await flushPromises()

    expect(apply).toHaveBeenCalledWith('p1', 2, { tenantId: 't1', digest: 'abc' })
    expect(document.body.textContent).toContain('新建 1 项，覆盖 0 项')
    expect(document.body.textContent).toContain('引用的角色在目标租户不存在')
    expect(wrapper.emitted('applied')).toHaveLength(1)
  })

  it('预览过期时作废预览并提示重新预览', async () => {
    const apply = vi.fn(() =>
      Promise.reject({
        type: 'about:blank',
        title: '',
        status: 409,
        code: 'ops.config_package.diff_stale',
        messageKey: 'error.ops.config_package.diff_stale',
        traceId: 'x',
      }),
    )
    const { wrapper } = mountDialog(apply)
    await flushPromises()
    ;(wrapper.vm as unknown as { $: { setupState: { tenantId: string } } }).$.setupState.tenantId =
      't1'
    await flushPromises()
    ;(document.body.querySelector('.config-apply__preview') as HTMLElement).click()
    await flushPromises()
    ;(document.body.querySelector('.config-apply__confirm') as HTMLElement).click()
    await flushPromises()

    expect(document.body.textContent).toContain('请重新预览差异')
    expect(
      (document.body.querySelector('.config-apply__confirm') as HTMLButtonElement).disabled,
    ).toBe(true)
  })

  it('导入请求期间关闭并重开对话框，迟到的结果不显示在新会话里', async () => {
    let resolveApply: (v: unknown) => void = () => {}
    const apply = vi.fn(() => new Promise((resolve) => (resolveApply = resolve)))
    const { wrapper } = mountDialog(apply)
    await flushPromises()
    ;(wrapper.vm as unknown as { $: { setupState: { tenantId: string } } }).$.setupState.tenantId =
      't1'
    await flushPromises()
    ;(document.body.querySelector('.config-apply__preview') as HTMLElement).click()
    await flushPromises()
    ;(document.body.querySelector('.config-apply__confirm') as HTMLElement).click()
    await flushPromises()

    await wrapper.setProps({ modelValue: false })
    await wrapper.setProps({ modelValue: true })
    await flushPromises()
    resolveApply({ created: 1, updated: 0, sections: [] })
    await flushPromises()

    expect(document.body.textContent).not.toContain('新建 1 项，覆盖 0 项')
    expect(wrapper.emitted('applied')).toHaveLength(1)
  })
})
