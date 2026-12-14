import type {
  FieldDefinitionDto,
  FormDefinitionDto,
  ProblemDetails,
  RoleSummaryDto,
} from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { vPermission } from '@/platform/directives/permission'
import { usePermissionStore } from '@/platform/permission/permission.store'

import FormDesignPage from './FormDesignPage.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const fields: FieldDefinitionDto[] = [
  {
    key: 'code',
    source: 'system',
    type: 'text',
    labelKey: 'field.basedata.material.code',
    required: true,
  },
  {
    key: 'name',
    source: 'system',
    type: 'text',
    labelKey: 'field.basedata.material.name',
    required: true,
  },
  { key: 'ext.color', source: 'custom', type: 'text', label: '颜色', required: false },
]

const shopForm: FormDefinitionDto = {
  id: 'f1',
  name: '车间表单',
  isDefault: false,
  details: [],
  roleIds: ['r1'],
  columns: 2,
  version: 3,
  groups: [
    { code: 'basic', title: '基本', fields: [{ key: 'code' }, { key: 'name', readonly: true }] },
  ],
}

const roles: RoleSummaryDto[] = [
  { id: 'r1', name: '工艺员', isPreset: false, userCount: 1, version: 1 },
]

const problem = (patch: Partial<ProblemDetails>): ProblemDetails => ({
  status: 400,
  code: 'common.validation.failed',
  messageKey: 'error.common.validation.failed',
  traceId: 'trace-1',
  ...patch,
})

function setup(forms: FormDefinitionDto[] = [shopForm]) {
  const pinia = createPinia()
  setActivePinia(pinia)
  usePermissionStore().apply({ isAdmin: true, codes: [] })
  const api = {
    kernel: {
      listBusinessObjects: vi.fn(() => Promise.resolve([{ code: 'basedata.material' }])),
      listRoles: vi.fn(() => Promise.resolve(roles)),
      listFields: vi.fn(() => Promise.resolve(fields)),
      listFormDefinitions: vi.fn(() => Promise.resolve(forms)),
      createFormDefinition: vi.fn(() => Promise.resolve({ ...shopForm, id: 'f2', version: 1 })),
      updateFormDefinition: vi.fn(() => Promise.resolve({ ...shopForm, version: 4 })),
      deleteFormDefinition: vi.fn(() => Promise.resolve()),
    },
  }
  return { pinia, api }
}

async function mountPage(ctx: ReturnType<typeof setup>) {
  document.body.innerHTML = ''
  const wrapper = mount(FormDesignPage, {
    global: {
      plugins: [ElementPlus, i18n, ctx.pinia],
      directives: { permission: vPermission },
      provide: { [API_CLIENTS]: ctx.api as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  await flushPromises()
  return wrapper
}

const button = (w: ReturnType<typeof mount>, text: string) =>
  w.findAll('button').find((b) => b.text() === text)

describe('FormDesignPage', () => {
  beforeEach(() => {
    document.body.innerHTML = ''
  })

  it('取对象的字段、表单设计与角色，显示第一套表单的分组与字段', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    expect(ctx.api.kernel.listFormDefinitions).toHaveBeenCalledWith('basedata.material')
    expect(wrapper.text()).toContain('车间表单')
    expect(wrapper.text()).toContain(t('field.basedata.material.code'))
    // 「颜色」没有放进分组，列在未放置里
    expect(wrapper.text()).toContain(t('ui.kernel.form_design.unplaced_hint'))
    expect(wrapper.text()).toContain('颜色')
  })

  it('没有任何设计时提示使用内置表单，并以全部字段起草新表单', async () => {
    const ctx = setup([])
    const wrapper = await mountPage(ctx)
    expect(wrapper.text()).toContain(t('ui.kernel.form_design.builtin_hint'))
    const inputs = wrapper.findAll('.form-layout__group tbody tr')
    expect(inputs).toHaveLength(3)
  })

  it('修改后保存：请求带版本号与布局，重新加载', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await flushPromises()
    expect(ctx.api.kernel.updateFormDefinition).toHaveBeenCalledWith('basedata.material', 'f1', {
      version: 3,
      name: '车间表单',
      isDefault: false,
      roleIds: ['r1'],
      columns: 2,
      groups: [
        {
          code: 'basic',
          title: '基本',
          fields: [{ key: 'code' }, { key: 'name', readonly: true }],
        },
      ],
    })
    expect(ctx.api.kernel.listFormDefinitions).toHaveBeenCalledTimes(2)
  })

  it('新增表单：名称为空时不提交，显示字段错误', async () => {
    const ctx = setup([])
    const wrapper = await mountPage(ctx)
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await flushPromises()
    expect(ctx.api.kernel.createFormDefinition).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain(t('validation.required'))
  })

  it('后端按路径返回的错误显示在对应字段上', async () => {
    const ctx = setup()
    ctx.api.kernel.updateFormDefinition.mockRejectedValueOnce(
      problem({
        errors: [
          {
            field: 'groups[0].fields[1].defaultValue',
            code: 'validation.required',
            messageKey: 'validation.required',
          },
        ],
      }),
    )
    const wrapper = await mountPage(ctx)
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await flushPromises()
    await new Promise((resolve) => setTimeout(resolve, 150))
    expect(wrapper.text()).toContain(t('validation.required'))
  })

  it('删除自建表单要确认', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await button(wrapper, t('common.action.delete'))?.trigger('click')
    await flushPromises()
    const confirm = [...document.body.querySelectorAll('.el-message-box button')].find(
      (b) => b.textContent?.trim() === t('common.action.delete'),
    ) as HTMLButtonElement
    confirm.click()
    await flushPromises()
    expect(ctx.api.kernel.deleteFormDefinition).toHaveBeenCalledWith('basedata.material', 'f1')
  })
})
