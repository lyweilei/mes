import type { PrintFieldsDto } from '@mes/api-client'
import { describe, expect, it } from 'vitest'

import {
  buildFieldTree,
  findField,
  imageFieldAccept,
  insertPlaceholder,
  isMoneyContent,
  singleField,
} from './field-tree'

const t = (key: string): string => key
const fields: PrintFieldsDto = {
  objectCode: 'basedata.material',
  fields: [
    { key: 'code', type: 'text', label: '编码' },
    { key: 'price', type: 'money', label: '单价' },
    { key: 'photo', type: 'image', label: '照片' },
    {
      key: 'uomId',
      type: 'reference',
      label: '单位',
      children: [{ key: 'uomId.name', type: 'text', label: '单位名称' }],
    },
  ],
  details: [{ key: 'lines', fields: [{ key: 'qty', type: 'decimal', label: '数量' }] }],
  systemVariables: [{ key: 'sys.today', type: 'date', label: '系统日期' }],
}

describe('field-tree', () => {
  it('主表：主表字段（引用字段下挂子字段）+ 系统变量', () => {
    const tree = buildFieldTree(t, fields, { scope: 'main' })
    expect(tree.map((node) => node.id)).toEqual(['main', 'system'])
    expect(tree[0]?.children?.map((node) => node.key)).toEqual(['code', 'price', 'photo', 'uomId'])
    expect(tree[0]?.children?.[3]?.children?.[0]?.key).toBe('uomId.name')
  })

  it('页眉页脚可加页码变量；明细列不带系统变量', () => {
    const tree = buildFieldTree(t, fields, { scope: 'main', allowPage: true })
    const keys = tree[1]?.children?.map((node) => node.key)
    expect(keys).toEqual(['sys.today', 'sys.page', 'sys.pages'])
    expect(buildFieldTree(t, fields, { scope: 'main', withoutSystem: true })).toHaveLength(1)
  })

  it('明细表只给该明细表的字段', () => {
    const tree = buildFieldTree(t, fields, { scope: 'lines' })
    expect(tree).toHaveLength(1)
    expect(tree[0]?.children?.map((node) => node.key)).toEqual(['qty'])
    expect(buildFieldTree(t, fields, { scope: 'missing' })).toEqual([])
  })

  it('按类型过滤：不满足的字段不出现，只有子字段满足时父节点保留但不可选', () => {
    const tree = buildFieldTree(t, fields, {
      scope: 'main',
      accept: (field) => field.key === 'uomId.name',
    })
    const uom = tree[0]?.children?.[0]
    expect(tree[0]?.children).toHaveLength(1)
    expect(uom?.key).toBeUndefined()
    expect(uom?.children?.[0]?.key).toBe('uomId.name')
  })

  it('图片字段：多图模式下附件类型也可选', () => {
    expect(imageFieldAccept(false)({ key: 'a', type: 'attachment' })).toBe(false)
    expect(imageFieldAccept(true)({ key: 'a', type: 'attachment' })).toBe(true)
    expect(imageFieldAccept(false)({ key: 'a', type: 'image' })).toBe(true)
  })

  it('findField / singleField / isMoneyContent', () => {
    expect(findField(fields, 'uomId.name')?.label).toBe('单位名称')
    expect(findField(fields, 'qty')?.type).toBe('decimal')
    expect(singleField(fields, ' {{price}} ')?.key).toBe('price')
    expect(singleField(fields, '价格 {{price}}')).toBeUndefined()
    expect(isMoneyContent(fields, '{{price}}')).toBe(true)
    expect(isMoneyContent(fields, '{{code}}')).toBe(false)
    expect(isMoneyContent(fields, '100')).toBe(false)
  })

  it('在光标处插入占位符；没有光标时追加', () => {
    expect(insertPlaceholder('编码：', 'code')).toEqual({ content: '编码：{{code}}', caret: 11 })
    expect(insertPlaceholder('ab', 'x', { start: 1, end: 1 })).toEqual({
      content: 'a{{x}}b',
      caret: 6,
    })
    expect(insertPlaceholder('abcd', 'x', { start: 1, end: 3 }).content).toBe('a{{x}}d')
  })
})
