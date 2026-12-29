import formSample from '@contracts/material.form.json'
import problemSample from '@contracts/material.validation-problem.json'
import recordSample from '@contracts/material.record.json'
import { createAppI18n, type FormSchema, type RecordData } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import SfForm from '@/platform/schema-form/SfForm.vue'

import MaterialFormDialog from './MaterialFormDialog.vue'

const i18n = createAppI18n()
const t = i18n.global.t
const record = recordSample as unknown as RecordData
const schemaOf = (mode: 'create' | 'edit') =>
  ({ ...(formSample as unknown as FormSchema), mode }) as FormSchema

const conflict = {
  status: 409,
  code: 'common.concurrency.conflict',
  messageKey: 'error.common.concurrency.conflict',
  traceId: 't-409',
}

function fakeApi() {
  return {
    kernel: {
      getFormSchema: vi.fn((_: string, mode?: string) =>
        Promise.resolve(schemaOf(mode === 'create' ? 'create' : 'edit')),
      ),
    },
    basedata: {
      getMaterial: vi.fn(() => Promise.resolve(record)),
      createMaterial: vi.fn(() => Promise.resolve(record)),
      updateMaterial: vi.fn(() => Promise.resolve({ ...record, version: record.version! + 1 })),
    },
  }
}

/** Element Plus 的表单错误显示与对话框动画有延时 */
const settle = async () => {
  await flushPromises()
  await new Promise((resolve) => setTimeout(resolve, 150))
  await flushPromises()
}

function mountDialog(recordId: string | null, api = fakeApi()) {
  const wrapper = mount(MaterialFormDialog, {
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
  return { wrapper, api }
}

function clickButton(text: string, root: ParentNode = document.body) {
  const button = [...root.querySelectorAll('button')].find((b) => b.textContent?.trim() === text)
  if (!button) {
    throw new Error(`button ${text} not found`)
  }
  button.click()
}

afterEach(() => {
  document.body.innerHTML = ''
})

describe('MaterialFormDialog', () => {
  it('新增：取 create 表单，保存提交表单值并关闭', async () => {
    const { wrapper, api } = mountDialog(null)
    await settle()
    expect(api.kernel.getFormSchema).toHaveBeenCalledWith('basedata.material', 'create')
    expect(document.querySelector('.material-editor.rtl .el-drawer__title')?.textContent).toContain(
      t('ui.basedata.material.create'),
    )
    expect(document.querySelector('.material-editor .sf-form__group .el-col-24')).toBeTruthy()
    expect(
      document.querySelector('.material-editor .el-drawer__footer .el-button--primary'),
    ).toBeTruthy()
    expect(api.basedata.getMaterial).not.toHaveBeenCalled()

    // 样例记录的表面处理是已停用选项：新录入不可选（契约 §3.4），新增时换成可用的
    const values = structuredClone(record.values) as { ext: Record<string, unknown> }
    values.ext.surface_treatment = null
    wrapper.findComponent(SfForm).vm.$emit('update:modelValue', values)
    await settle()
    clickButton(t('common.action.save'))
    await settle()

    const [request] = api.basedata.createMaterial.mock.calls[0] as unknown as [
      { version?: number; values: Record<string, unknown> },
    ]
    expect(request.version).toBeUndefined()
    expect(request.values.code).toBe(record.values.code)
    expect(request.values.ext).not.toHaveProperty('unit_weight_kg') // 计算字段不提交
    expect(wrapper.emitted('saved')).toHaveLength(1)
    expect(wrapper.props('open')).toBe(false)
  })

  it('前端校验不通过时不提交', async () => {
    const { api } = mountDialog(null)
    await settle()
    clickButton(t('common.action.save'))
    await settle()
    expect(api.basedata.createMaterial).not.toHaveBeenCalled()
    expect(document.body.textContent).toContain(t('validation.required'))
  })

  it('编辑：取 edit 表单与记录，保存带版本号', async () => {
    const { wrapper, api } = mountDialog(record.id)
    await settle()
    expect(document.querySelector('.material-editor.rtl .el-drawer__title')?.textContent).toContain(
      t('ui.basedata.material.dialog.edit'),
    )
    expect(api.kernel.getFormSchema).toHaveBeenCalledWith('basedata.material', 'edit')
    expect(api.basedata.getMaterial).toHaveBeenCalledWith(record.id)

    clickButton(t('common.action.save'))
    await settle()
    expect(api.basedata.updateMaterial).toHaveBeenCalledWith(
      record.id,
      expect.objectContaining({ version: record.version }),
    )
    expect(wrapper.emitted('saved')?.[0]?.[0]).toMatchObject({ version: record.version! + 1 })
  })

  it('后端 400 的字段错误回填到表单，对话框保持打开', async () => {
    const api = fakeApi()
    api.basedata.updateMaterial.mockRejectedValueOnce(problemSample)
    const { wrapper } = mountDialog(record.id, api)
    await settle()
    clickButton(t('common.action.save'))
    await settle()

    const firstError = (problemSample as { errors: { messageKey: string }[] }).errors[0]!
    expect(document.body.querySelector('.el-form-item__error')?.textContent).toBeTruthy()
    expect(document.body.textContent).toContain(t(firstError.messageKey, {}))
    expect(wrapper.props('open')).toBe(true)
    expect(wrapper.emitted('saved')).toBeUndefined()
  })

  it('409 冲突：确认后重新加载记录', async () => {
    const api = fakeApi()
    api.basedata.updateMaterial.mockRejectedValueOnce(conflict)
    mountDialog(record.id, api)
    await settle()
    api.basedata.getMaterial.mockResolvedValueOnce({
      ...record,
      version: 9,
      values: { ...record.values, name: '别人改的名' },
    })

    clickButton(t('common.action.save'))
    await settle()
    const box = document.body.querySelector('.el-message-box')!
    expect(box.textContent).toContain(t('error.common.concurrency.conflict'))
    clickButton(t('common.action.reload'), box)
    await settle()

    expect(api.basedata.getMaterial).toHaveBeenCalledTimes(2)
    const name = [...document.body.querySelectorAll('input')].find(
      (input) => input.value === '别人改的名',
    )
    expect(name).toBeDefined()

    clickButton(t('common.action.save'))
    await settle()
    expect(api.basedata.updateMaterial).toHaveBeenLastCalledWith(
      record.id,
      expect.objectContaining({ version: 9 }),
    )
  })

  it('加载失败时提示并关闭', async () => {
    const api = fakeApi()
    api.basedata.getMaterial.mockRejectedValueOnce({
      status: 404,
      code: 'common.resource.not_found',
      messageKey: 'error.common.resource.not_found',
      traceId: 't-404',
    })
    const { wrapper } = mountDialog(record.id, api)
    await settle()
    expect(document.body.textContent).toContain(t('error.common.resource.not_found'))
    expect(wrapper.props('open')).toBe(false)
  })
})
