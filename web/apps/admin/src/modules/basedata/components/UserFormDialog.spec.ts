import type { DepartmentDto, ProblemDetails, UserDto } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import UserFormDialog from './UserFormDialog.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const departments: DepartmentDto[] = [
  {
    id: 'd1',
    code: 'D1',
    name: '生产部',
    parentId: null,
    isEnabled: true,
    version: 1,
    createdAt: '',
    updatedAt: '',
  },
]
const user: UserDto = {
  id: 'u1',
  account: 'zhang',
  name: '张三',
  phone: '13900139000',
  departmentIds: ['d1'],
  isEnabled: true,
  isTenantAdmin: false,
  version: 3,
  createdAt: '',
  updatedAt: '',
}

function setup() {
  return {
    basedata: {
      createUser: vi.fn(() => Promise.resolve(user)),
      updateUser: vi.fn(() => Promise.resolve(user)),
      getUser: vi.fn(),
    },
  }
}

async function mountDialog(api: ReturnType<typeof setup>, value: UserDto | null) {
  document.body.innerHTML = ''
  const wrapper = mount(UserFormDialog, {
    props: { open: false, departments, user: value },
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

const save = () =>
  [...document.body.querySelectorAll('button')].find(
    (b) => b.textContent?.trim() === t('common.action.save'),
  )
const inputs = () => [...document.body.querySelectorAll<HTMLInputElement>('.el-form input')]
function type(input: HTMLInputElement | undefined, value: string): void {
  input!.value = value
  input!.dispatchEvent(new Event('input'))
}

describe('UserFormDialog', () => {
  it('新增：必填与手机号格式在本地校验，不通过不发请求', async () => {
    const api = setup()
    await mountDialog(api, null)
    const [account, name, phone] = inputs()
    type(account, 'wang')
    type(name, '王五')
    type(phone, '12345')
    save()?.click()
    await flushPromises()

    expect(api.basedata.createUser).not.toHaveBeenCalled()
    await vi.waitFor(() => expect(document.body.textContent).toContain(t('validation.pattern')))
  })

  it('新增：提交裁剪后的账号、姓名与手机号', async () => {
    const api = setup()
    const wrapper = await mountDialog(api, null)
    const [account, name, phone] = inputs()
    type(account, ' wang ')
    type(name, '王五')
    type(phone, '13700137000')
    save()?.click()
    await flushPromises()

    expect(api.basedata.createUser).toHaveBeenCalledWith(
      expect.objectContaining({
        account: 'wang',
        name: '王五',
        phone: '13700137000',
        isEnabled: true,
      }),
    )
    expect(wrapper.emitted('saved')).toHaveLength(1)
  })

  it('修改：账号与手机号不可改，带原值与版本号提交', async () => {
    const api = setup()
    await mountDialog(api, user)
    const [account, , phone] = inputs()
    expect(account?.disabled).toBe(true)
    expect(phone?.disabled).toBe(true)
    save()?.click()
    await flushPromises()

    expect(api.basedata.updateUser).toHaveBeenCalledWith(
      'u1',
      expect.objectContaining({
        account: 'zhang',
        phone: '13900139000',
        departmentIds: ['d1'],
        version: 3,
      }),
    )
  })

  it('用户数已满：后端拒绝时提示已用 / 购买，对话框保持打开', async () => {
    const api = setup()
    const problem: ProblemDetails = {
      status: 422,
      code: 'basedata.user.limit_reached',
      messageKey: 'error.basedata.user.limit_reached',
      args: { used: 5, limit: 5 },
      traceId: 'x',
    }
    api.basedata.createUser.mockRejectedValueOnce(problem)
    const wrapper = await mountDialog(api, null)
    const [account, name, phone] = inputs()
    type(account, 'wang')
    type(name, '王五')
    type(phone, '13700137000')
    save()?.click()
    await flushPromises()

    expect(document.body.textContent).toContain(
      t('error.basedata.user.limit_reached', { used: 5, limit: 5 }),
    )
    expect(wrapper.emitted('saved')).toBeUndefined()
  })
})
