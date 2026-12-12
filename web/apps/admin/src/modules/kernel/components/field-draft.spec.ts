import type { FieldDefinitionDto } from '@mes/api-client'
import { describe, expect, it } from 'vitest'

import {
  customFieldCode,
  draftFromField,
  emptyDraft,
  toCreateRequest,
  toUpdateRequest,
  validateDraft,
  type FieldDraft,
} from './field-draft'

const draft = (patch: Partial<FieldDraft>): FieldDraft => ({
  ...emptyDraft(),
  code: 'customer_part_no',
  name: '客户料号',
  ...patch,
})

const fieldsOf = (value: FieldDraft, creating = true) =>
  validateDraft(value, creating).map((error) => `${error.field}:${error.messageKey}`)

describe('field-draft', () => {
  it('新增请求：文本字段只带适用的规则，空白的帮助提示省略', () => {
    const request = toCreateRequest(
      draft({ filterable: true, help: '  ', maxLength: 30, min: '1', scale: 2 }),
    )
    expect(request).toEqual({
      code: 'customer_part_no',
      type: 'text',
      name: '客户料号',
      help: null,
      required: false,
      filterable: true,
      listVisible: true,
      exportable: true,
      options: null,
      scale: null,
      rules: { maxLength: 30 },
      attachment: null,
    })
  })

  it('新增请求：选择类型带选项，停用标记只在停用时给出', () => {
    const request = toCreateRequest(
      draft({
        type: 'select',
        options: [
          { value: 'a', label: ' 甲 ', disabled: false, saved: false },
          { value: 'b', label: '乙', disabled: true, saved: false },
        ],
      }),
    )
    expect(request.options).toEqual([
      { value: 'a', label: '甲' },
      { value: 'b', label: '乙', disabled: true },
    ])
    expect(request.rules).toBeNull()
  })

  it('小数字段带小数位数与范围', () => {
    const request = toCreateRequest(draft({ type: 'decimal', scale: 2, min: '0', max: '99.5' }))
    expect(request.scale).toBe(2)
    expect(request.rules).toEqual({ min: '0', max: '99.5' })
  })

  it('由字段定义得到草稿，修改请求带回版本与类型', () => {
    const field: FieldDefinitionDto = {
      key: 'ext.color',
      source: 'custom',
      type: 'select',
      label: '颜色',
      options: [{ value: 'red', label: '红' }],
      required: true,
      filterable: true,
      listVisible: false,
      exportable: true,
      version: 42,
    }
    const value = draftFromField(field)
    expect(value.code).toBe('color')
    expect(value.options).toEqual([{ value: 'red', label: '红', disabled: false, saved: true }])
    expect(toUpdateRequest(value)).toMatchObject({
      version: 42,
      type: 'select',
      name: '颜色',
      required: true,
      filterable: true,
      listVisible: false,
      options: [{ value: 'red', label: '红' }],
    })
    expect(toUpdateRequest(value)).not.toHaveProperty('code')
  })

  it('customFieldCode 去掉 ext. 前缀', () => {
    expect(customFieldCode('ext.abc')).toBe('abc')
    expect(customFieldCode('code')).toBe('code')
  })

  it('校验编码、名称（新增时）', () => {
    expect(fieldsOf(draft({ code: '', name: '' }))).toEqual([
      'code:validation.required',
      'name:validation.required',
    ])
    expect(fieldsOf(draft({ code: 'Abc' }))).toEqual(['code:validation.pattern'])
    expect(fieldsOf(draft({ name: '长'.repeat(51) }))).toEqual(['name:validation.max_length'])
    // 修改时编码不可改，不再校验
    expect(fieldsOf(draft({ code: '' }), false)).toEqual([])
  })

  it('校验选项：至少一个、值格式、重复、名称必填', () => {
    expect(fieldsOf(draft({ type: 'multiSelect', options: [] }))).toEqual([
      'options:validation.required',
    ])
    expect(
      fieldsOf(
        draft({
          type: 'select',
          options: [
            { value: 'a', label: '甲', disabled: false, saved: false },
            { value: 'a', label: '', disabled: false, saved: false },
            { value: 'A-1', label: '丙', disabled: false, saved: false },
          ],
        }),
      ),
    ).toEqual([
      'options[1].value:error.common.code.duplicated',
      'options[1].label:validation.required',
      'options[2].value:validation.pattern',
    ])
  })

  it('校验范围：整数、小数位数、最小不大于最大', () => {
    expect(fieldsOf(draft({ type: 'integer', min: '1.5' }))).toEqual([
      'rules.min:validation.integer',
    ])
    expect(fieldsOf(draft({ type: 'integer', min: '10', max: '9' }))).toEqual([
      'rules.min:validation.max',
    ])
    expect(fieldsOf(draft({ type: 'decimal', scale: 1, max: '1.25' }))).toEqual([
      'rules.max:validation.decimal_scale',
    ])
    expect(fieldsOf(draft({ type: 'decimal', min: 'abc' }))).toEqual([
      'rules.min:validation.decimal',
    ])
    // 不适用的规则不校验（也不会提交）
    expect(fieldsOf(draft({ type: 'text', min: 'abc' }))).toEqual([])
  })

  it('校验字数与正则', () => {
    expect(fieldsOf(draft({ minLength: 5, maxLength: 3 }))).toEqual([
      'rules.minLength:validation.max',
    ])
    expect(fieldsOf(draft({ maxLength: 20000 }))).toEqual(['rules.maxLength:validation.max'])
    expect(fieldsOf(draft({ pattern: '[a-' }))).toEqual(['rules.pattern:validation.pattern'])
    expect(fieldsOf(draft({ pattern: '[A-Z]{2}\\d+' }))).toEqual([])
  })

  it('引用字段：创建带引用对象且必选，修改请求不再带', () => {
    expect(fieldsOf(draft({ type: 'reference' }))).toEqual(['referenceObject:validation.required'])
    const request = toCreateRequest(draft({ type: 'reference', referenceObject: 'basedata.unit' }))
    expect(request).toMatchObject({ type: 'reference', referenceObject: 'basedata.unit' })
    expect(toCreateRequest(draft({ referenceObject: 'basedata.unit' }))).not.toHaveProperty(
      'referenceObject',
    )
    expect(toUpdateRequest(draft({ type: 'reference' }))).not.toHaveProperty('referenceObject')
    expect(fieldsOf(draft({ type: 'reference' }), false)).toEqual([])
  })

  it('附件字段：配置只在有值时给出，扩展名统一小写并拆分', () => {
    expect(toCreateRequest(draft({ type: 'attachment' })).attachment).toBeNull()
    const request = toCreateRequest(
      draft({
        type: 'attachment',
        attachmentMaxCount: 3,
        attachmentMaxSizeMb: 10,
        attachmentAccept: '.PDF, .png；.jpg',
      }),
    )
    expect(request.attachment).toEqual({
      maxCount: 3,
      maxSizeMb: 10,
      accept: ['.pdf', '.png', '.jpg'],
    })
    expect(toCreateRequest(draft({ attachmentMaxCount: 3 })).attachment).toBeNull()
  })

  it('附件字段校验：数量、大小边界与扩展名格式，路径同后端', () => {
    expect(
      fieldsOf(
        draft({
          type: 'attachment',
          attachmentMaxCount: 21,
          attachmentMaxSizeMb: 0,
          attachmentAccept: 'pdf',
        }),
      ),
    ).toEqual([
      'attachment.maxCount:validation.max',
      'attachment.maxSizeMb:validation.min',
      'attachment.accept:validation.pattern',
    ])
    expect(fieldsOf(draft({ type: 'attachment', attachmentAccept: '.pdf' }))).toEqual([])
  })

  it('读取附件 / 引用字段还原草稿', () => {
    const read = draftFromField({
      key: 'ext.drawing',
      source: 'custom',
      type: 'attachment',
      label: '图纸',
      attachment: { maxCount: 2, accept: ['.pdf', '.dwg'] },
    })
    expect(read).toMatchObject({ attachmentMaxCount: 2, attachmentAccept: '.pdf, .dwg' })
    expect(
      draftFromField({
        key: 'ext.unit',
        source: 'custom',
        type: 'reference',
        reference: { objectCode: 'basedata.unit', lookupUrl: '/x' },
      }).referenceObject,
    ).toBe('basedata.unit')
  })
})
