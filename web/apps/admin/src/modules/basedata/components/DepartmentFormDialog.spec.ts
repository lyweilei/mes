import type { DepartmentDto, ProblemDetails } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import DepartmentFormDialog from './DepartmentFormDialog.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const base = { isEnabled: true, version: 3, createdAt: '', updatedAt: '' }
const departments: DepartmentDto[] = [
  { ...base, id: 'a', code: 'A', name: '生产部', parentId: null },
  { ...base, id: 'b', code: 'B', name: '装配班', parentId: 'a' },
]

function setup() {
  const api = {
    basedata: {
      listUsers: vi.fn(() => Promise.resolve({ items: [] })),
      createDepartment: vi.fn(() => Promise.resolve(departments[0])),
      updateDepartment: vi.fn(() => Promise.resolve(departments[0])),
      getDepartment: vi.fn(),
    },
  }
  return api
}

async function mountDialog(api: ReturnType<typeof setup>, department: DepartmentDto | null) {
  document.body.innerHTML = ''
  const wrapper = mount(DepartmentFormDialog, {
    props: { open: false, departments, department, leaders: new Map() },
    global: {
      plugins: [ElementPlus, i18n],
      provide: { [API_CLIENTS]: api as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  await wrapper.setProps({ open: true })
  await flushPromises()
  return wrapper
}

const saveButton = () =>
  [...document.body.querySelectorAll('button')].find(
    (b) => b.textContent?.trim() === t('common.action.save'),
  )

describe('DepartmentFormDialog', () => {
  it('新增：编码与名称必填，校验不通过不发请求', async () => {
    const api = setup()
    await mountDialog(api, null)
    saveButton()?.click()
    await flushPromises()

    expect(api.basedata.createDepartment).not.toHaveBeenCalled()
    // 错误文案由 Element Plus 延迟一帧渲染
    await vi.waitFor(() => expect(document.body.textContent).toContain(t('validation.required')))
  })

  it('新增：提交裁剪后的编码与名称', async () => {
    const api = setup()
    const wrapper = await mountDialog(api, null)
    const [code, name] = [...document.body.querySelectorAll<HTMLInputElement>('.el-form input')]
    code!.value = ' D01 '
    code!.dispatchEvent(new Event('input'))
    name!.value = '车间'
    name!.dispatchEvent(new Event('input'))
    saveButton()?.click()
    await flushPromises()

    expect(api.basedata.createDepartment).toHaveBeenCalledWith(
      expect.objectContaining({ code: 'D01', name: '车间', parentId: null, isEnabled: true }),
    )
    expect(wrapper.emitted('saved')).toHaveLength(1)
  })

  it('修改：编码不可改且不随请求提交，带上版本号', async () => {
    const api = setup()
    await mountDialog(api, departments[1]!)
    const code = document.body.querySelector<HTMLInputElement>('.el-form input')

    expect(code?.disabled).toBe(true)
    saveButton()?.click()
    await flushPromises()

    const [id, body] = api.basedata.updateDepartment.mock.calls[0] as unknown as [
      string,
      Record<string, unknown>,
    ]
    expect(id).toBe('b')
    expect(body).toMatchObject({ name: '装配班', parentId: 'a', version: 3 })
    expect(body).not.toHaveProperty('code')
  })

  it('后端字段级错误回填到对应输入框', async () => {
    const api = setup()
    const problem: ProblemDetails = {
      status: 422,
      code: 'common.code.duplicated',
      messageKey: 'error.common.code.duplicated',
      traceId: 'x',
      errors: [{ field: 'name', code: 'validation.required', messageKey: 'validation.required' }],
    }
    api.basedata.updateDepartment.mockRejectedValueOnce(problem)
    await mountDialog(api, departments[0]!)
    saveButton()?.click()
    await flushPromises()

    await vi.waitFor(() =>
      expect(document.body.querySelector('.el-form-item__error')?.textContent).toBe(
        t('validation.required'),
      ),
    )
  })
})
