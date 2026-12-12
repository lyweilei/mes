import type { MaterialCategoryDto } from '@mes/api-client'
import { describe, expect, it } from 'vitest'

import { buildCategoryTree, filterCategoryTree, selfAndDescendantIds } from './category-tree'

const item = (id: string, code: string, parentId: string | null = null): MaterialCategoryDto => ({
  id,
  code,
  name: `名称${code}`,
  parentId,
  version: 1,
  createdAt: '',
  updatedAt: '',
})
const items = [item('1', 'RAW'), item('2', 'STEEL', '1'), item('3', 'BAR', '2'), item('4', 'FIN')]

describe('category-tree', () => {
  it('按上级组树，上级缺失的当根', () => {
    const tree = buildCategoryTree([...items, item('9', 'LOST', 'gone')])
    expect(tree.map((n) => n.code)).toEqual(['RAW', 'FIN', 'LOST'])
    expect(tree[0]!.children[0]!.children[0]!.code).toBe('BAR')
  })

  it('过滤保留命中项的上级', () => {
    const result = filterCategoryTree(buildCategoryTree(items), 'bar')
    expect(result).toHaveLength(1)
    expect(result[0]!.children[0]!.children[0]!.code).toBe('BAR')
    expect(filterCategoryTree(buildCategoryTree(items), '')).toHaveLength(2)
  })

  it('自己与下级', () => {
    expect([...selfAndDescendantIds(items, '1')].sort()).toEqual(['1', '2', '3'])
  })
})
