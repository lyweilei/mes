import type { FieldDefinitionDto, FormDefinitionDto } from '@mes/api-client'
import { describe, expect, it } from 'vitest'

import {
  addField,
  addGroup,
  clampSpans,
  defaultKind,
  draftFromDefinition,
  emptyFormDraft,
  moveField,
  moveFieldToGroup,
  moveGroup,
  removeGroup,
  toRequest,
  unplacedKeys,
  validateFormDraft,
} from './form-draft'

const fields: FieldDefinitionDto[] = [
  { key: 'code', source: 'system', type: 'text', required: true },
  { key: 'name', source: 'system', type: 'text', required: true },
  { key: 'ext.color', source: 'custom', type: 'text', required: false },
]
const keys = fields.map((field) => field.key)

const paths = (draft: ReturnType<typeof emptyFormDraft>) =>
  validateFormDraft(draft, fields).map((error) => error.field)

describe('form-draft', () => {
  it('初始草稿把全部字段放进一个分组', () => {
    const draft = emptyFormDraft(keys, '基本信息')
    expect(draft.groups).toHaveLength(1)
    expect(draft.groups[0]!.fields.map((item) => item.key)).toEqual(keys)
    expect(unplacedKeys(draft, keys)).toEqual([])
  })

  it('请求只带有意义的属性，读取后再提交保持不变', () => {
    const dto: FormDefinitionDto = {
      id: 'f1',
      name: '车间表单',
      isDefault: true,
      details: [],
      roleIds: ['r1'],
      columns: 3,
      version: 4,
      groups: [
        {
          code: 'basic',
          title: '基本',
          columns: 2,
          fields: [
            { key: 'code', readonly: true, span: 2 },
            { key: 'ext.color', hidden: true, defaultValue: 'red' },
          ],
        },
      ],
    }
    const draft = draftFromDefinition(dto)
    expect(draft.groups[0]!.fields[0]).toMatchObject({ readonly: true, span: 2, hidden: false })
    const request = toRequest(draft)
    expect(request.version).toBe(4)
    expect(request.groups![0]!.fields).toEqual([
      { key: 'code', readonly: true, span: 2 },
      { key: 'ext.color', hidden: true, defaultValue: 'red' },
    ])
    expect(toRequest(emptyFormDraft(keys, 'x'))).not.toHaveProperty('version')
  })

  it('字段上下移动、跨组移动，边界不动', () => {
    const draft = emptyFormDraft(keys, 'A')
    addGroup(draft, 'B')
    expect(draft.groups[1]!.code).toBe('group_2')
    moveField(draft.groups[0]!, 0, -1)
    expect(draft.groups[0]!.fields[0]!.key).toBe('code')
    moveField(draft.groups[0]!, 0, 1)
    expect(draft.groups[0]!.fields.map((item) => item.key)).toEqual(['name', 'code', 'ext.color'])
    moveFieldToGroup(draft, 0, 0, 1)
    expect(draft.groups[1]!.fields.map((item) => item.key)).toEqual(['name'])
    expect(draft.groups[0]!.fields).toHaveLength(2)
    moveGroup(draft, 1, -1)
    expect(draft.groups[0]!.title).toBe('B')
  })

  it('删除分组后字段回到未放置，可再加入', () => {
    const draft = emptyFormDraft(keys, 'A')
    addGroup(draft, 'B')
    removeGroup(draft, 0)
    expect(unplacedKeys(draft, keys)).toEqual(keys)
    addField(draft.groups[0]!, 'name')
    expect(unplacedKeys(draft, keys)).toEqual(['code', 'ext.color'])
  })

  it('跨组、改列数时跨列数收敛', () => {
    const draft = emptyFormDraft(keys, 'A')
    draft.columns = 4
    draft.groups[0]!.fields[0]!.span = 4
    addGroup(draft, 'B')
    draft.groups[1]!.columns = 2
    moveFieldToGroup(draft, 0, 0, 1)
    expect(draft.groups[1]!.fields[0]!.span).toBe(2)
    draft.groups[0]!.fields[0]!.span = 4
    draft.columns = 1
    clampSpans(draft)
    expect(draft.groups[0]!.fields[0]!.span).toBe(1)
  })

  it('合法草稿通过校验', () => {
    const draft = emptyFormDraft(keys, 'A')
    draft.name = '默认'
    expect(paths(draft)).toEqual([])
  })

  it('按后端路径报错：名称、列数、分组、跨列', () => {
    const draft = emptyFormDraft(keys, '')
    draft.columns = 5
    draft.groups[0]!.code = 'Bad'
    draft.groups[0]!.fields[0]!.span = 9
    draft.groups[0]!.columns = 2
    addGroup(draft, 'B')
    draft.groups[1]!.code = 'bad'
    draft.groups[0]!.code = 'bad'
    expect(paths(draft)).toEqual([
      'name',
      'columns',
      'groups[0].title',
      'groups[0].fields[0].span',
      'groups[1].code',
      'groups[1].fields',
    ])
  })

  it('必填字段隐藏必须有默认值', () => {
    const draft = emptyFormDraft(keys, 'A')
    draft.name = 'x'
    draft.groups[0]!.fields[0]!.hidden = true
    draft.groups[0]!.fields[2]!.hidden = true
    expect(paths(draft)).toEqual(['groups[0].fields[0].defaultValue'])
    draft.groups[0]!.fields[0]!.defaultValue = 'M001'
    expect(paths(draft)).toEqual([])
  })

  it('默认值类型：文本 / 数值 / 选项 / 开关可设，引用、附件、计算不可', () => {
    expect(defaultKind('textarea')).toBe('text')
    expect(defaultKind('decimal')).toBe('decimal')
    expect(defaultKind('switch')).toBe('switch')
    expect(defaultKind('reference')).toBeNull()
    expect(defaultKind('attachment')).toBeNull()
    expect(defaultKind('formula')).toBeNull()
  })
})
