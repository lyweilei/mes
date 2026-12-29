import formSample from '@contracts/material.form.json'
import problemSample from '@contracts/material.validation-problem.json'
import recordSample from '@contracts/material.record.json'
import {
  createAppI18n,
  createFormValues,
  type FieldError,
  type FormMode,
  type FormSchema,
  type JsonValue,
  type RecordData,
} from '@mes/shared'
import { mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it } from 'vitest'
import { nextTick, ref } from 'vue'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import SfForm from './SfForm.vue'

const sample = formSample as unknown as FormSchema
const record = recordSample as unknown as RecordData
const i18n = createAppI18n()
const t = i18n.global.t

function mountForm(mode: FormMode = 'edit', overrides: Partial<FormSchema> = {}) {
  const schema: FormSchema = { ...sample, ...overrides, mode }
  const values = ref<Record<string, JsonValue>>(
    createFormValues(schema, mode === 'create' ? undefined : record),
  )
  const wrapper = mount(SfForm, {
    props: {
      schema,
      modelValue: values.value,
      'onUpdate:modelValue': (next: Record<string, JsonValue>) => {
        values.value = next
        void wrapper.setProps({ modelValue: next })
      },
      display: mode === 'create' ? null : record.display,
      original: mode === 'create' ? null : record.values,
    },
    global: {
      plugins: [ElementPlus, i18n],
      // 样例里有附件字段，其控件会取用 API 客户端（文件名查询）
      provide: {
        [API_CLIENTS]: {
          kernel: { getAttachment: () => Promise.resolve({ fileName: '文件' }) },
        } as unknown as ApiClients,
      },
    },
  })
  return { wrapper, values }
}

/** Element Plus 的表单项错误状态有 100ms 防抖 */
const settle = async () => {
  // 等字段收到新的 error 属性，再开始等待 Element Plus 的防抖计时。
  await nextTick()
  await new Promise((resolve) => setTimeout(resolve, 120))
  await nextTick()
}

const field = (wrapper: ReturnType<typeof mountForm>['wrapper'], key: string) =>
  wrapper.find(`[data-field="${key}"]`)

describe('SfForm 布局', () => {
  it('按分组渲染可见字段，布局隐藏的字段不渲染', () => {
    const { wrapper } = mountForm()
    expect(wrapper.findAll('.sf-form__group')).toHaveLength(2)
    expect(wrapper.find('.sf-form__group-title').text()).toBe(t('ui.basedata.material.group.basic'))
    expect(field(wrapper, 'ext.customer_part_no').exists()).toBe(true)
    expect(field(wrapper, 'ext.legacy_code').exists()).toBe(false)
  })

  it('名称：文本优先于资源键', () => {
    const { wrapper } = mountForm()
    expect(field(wrapper, 'spec').find('.el-form-item__label').text()).toBe('规格')
    expect(field(wrapper, 'name').find('.el-form-item__label').text()).toBe(
      t('field.basedata.material.name'),
    )
  })

  it('span 占满分组列数', () => {
    const { wrapper } = mountForm()
    const remark = field(wrapper, 'ext.remark').element.closest('.el-col')
    expect(remark?.classList.contains('el-col-24')).toBe(true)
  })

  it('帮助提示显示在字段下方', () => {
    const { wrapper } = mountForm()
    expect(field(wrapper, 'ext.customer_part_no').find('.sf-field__help').text()).toBe(
      '客户图纸上的料号，格式如 CP-778',
    )
  })

  it('不支持的契约主版本拒绝渲染', () => {
    const { wrapper } = mountForm('edit', { schemaVersion: '2.0' })
    expect(wrapper.find('.el-result').exists()).toBe(true)
    expect(wrapper.find('form').exists()).toBe(false)
  })
})

describe('SfForm 只读展示', () => {
  it('只读字段、引用、计算字段显示为文本', () => {
    const { wrapper } = mountForm()
    expect(field(wrapper, 'code').find('input').exists()).toBe(false)
    expect(field(wrapper, 'code').find('.sf-field__text').text()).toBe('M-0001')
    expect(field(wrapper, 'status').text()).toContain(t('enum.basedata.material_status.active'))
    expect(field(wrapper, 'categoryId').text()).toContain('结构件')
    expect(field(wrapper, 'ext.unit_weight_kg').text()).toContain('0.785')
  })

  it('查看模式下所有字段只读，必填标记不显示', () => {
    const { wrapper } = mountForm('view')
    expect(wrapper.find('input').exists()).toBe(false)
    expect(wrapper.find('textarea').exists()).toBe(false)
    expect(wrapper.find('.is-required').exists()).toBe(false)
    expect(field(wrapper, 'ext.is_key_part').text()).toContain(t('common.value.yes'))
    expect(field(wrapper, 'ext.colors').findAll('.el-tag')).toHaveLength(2)
  })
})

describe('SfForm 编辑与校验', () => {
  it('输入写回自定义字段的 ext 路径', async () => {
    const { wrapper, values } = mountForm()
    await field(wrapper, 'ext.customer_part_no').find('input').setValue('AB-1')
    expect((values.value.ext as Record<string, JsonValue>).customer_part_no).toBe('AB-1')
  })

  it('整数输入按数字写回，小数按字符串写回', async () => {
    const { wrapper, values } = mountForm()
    await field(wrapper, 'ext.shelf_life_days').find('input').setValue('180')
    await field(wrapper, 'ext.safety_stock').find('input').setValue('12.5')
    const ext = values.value.ext as Record<string, JsonValue>
    expect(ext.shelf_life_days).toBe(180)
    expect(ext.safety_stock).toBe('12.5')
  })

  it('离开字段时按契约规则校验，再次输入时清除错误', async () => {
    const { wrapper } = mountForm()
    const input = field(wrapper, 'ext.customer_part_no').find('input')
    await input.setValue('cp-1')
    await input.trigger('change')
    await settle()
    expect(field(wrapper, 'ext.customer_part_no').find('.el-form-item__error').text()).toBe(
      t('validation.pattern'),
    )

    await input.setValue('CP-1')
    await settle()
    expect(field(wrapper, 'ext.customer_part_no').find('.el-form-item__error').exists()).toBe(false)
  })

  it('同一时刻的连续修改都保留，change 时按最新值校验', async () => {
    const { wrapper, values } = mountForm()
    // 不等父组件回传新值（不 await），连续修改两个字段再触发 change
    void field(wrapper, 'ext.shelf_life_days').find('input').setValue('0')
    void field(wrapper, 'ext.remark').find('textarea').setValue('x')
    void field(wrapper, 'ext.shelf_life_days').find('input').trigger('change')
    await settle()

    const ext = values.value.ext as Record<string, JsonValue>
    expect(ext.shelf_life_days).toBe(0)
    expect(ext.remark).toBe('x')
    expect(field(wrapper, 'ext.shelf_life_days').find('.el-form-item__error').text()).toBe(
      t('validation.min', { min: '1' }),
    )
  })

  it('validate() 校验全部字段并显示错误', async () => {
    const { wrapper } = mountForm('create')
    const form = wrapper.vm as unknown as { validate: () => boolean }

    expect(form.validate()).toBe(false)
    await settle()
    expect(field(wrapper, 'name').find('.el-form-item__error').text()).toBe(
      t('validation.required'),
    )
    expect(field(wrapper, 'name').classes()).toContain('is-required')
  })

  it('编辑样例记录原样提交时校验通过（保留的停用选项不报错）', () => {
    const { wrapper } = mountForm()
    expect((wrapper.vm as unknown as { validate: () => boolean }).validate()).toBe(true)
  })

  it('服务端错误挂到字段上，对应不到可见字段的作为表单级提示', async () => {
    const { wrapper } = mountForm()
    const errors: FieldError[] = [
      ...(problemSample as { errors: FieldError[] }).errors,
      { field: 'ext.legacy_code', code: 'validation.required', messageKey: 'validation.required' },
    ]
    ;(wrapper.vm as unknown as { setErrors: (e: FieldError[]) => void }).setErrors(errors)
    await settle()

    expect(field(wrapper, 'ext.customer_part_no').find('.el-form-item__error').text()).toBe(
      t('validation.max_length', { max: 20 }),
    )
    expect(field(wrapper, 'ext.safety_stock').find('.el-form-item__error').text()).toBe(
      t('validation.decimal_scale', { scale: 3 }),
    )
    expect(wrapper.find('.sf-form__alert').text()).toContain(
      `旧系统编码: ${t('validation.required')}`,
    )
  })

  it('自动编码的编码字段灰显并提示「系统自动编码」', () => {
    const fields = sample.fields.map((f) => (f.key === 'code' ? { ...f, autoGenerated: true } : f))
    const { wrapper } = mountForm('create', { fields })

    const input = field(wrapper, 'code').find('input')
    expect(input.attributes('disabled')).toBeDefined()
    expect(input.attributes('placeholder')).toBe(t('common.placeholder.auto_code'))
  })
})
