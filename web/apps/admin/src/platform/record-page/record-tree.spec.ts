import type { RecordData } from '@mes/shared'
import { describe, expect, it } from 'vitest'

import { buildRecordTree, filterRecordTree } from './record-tree'

const row = (id: string, code: string, parentId: string | null = null): RecordData => ({
  id,
  version: 1,
  values: { code, name: `名称${code}`, parentId },
})
const rows = [row('1', 'RAW'), row('2', 'STEEL', '1'), row('3', 'BAR', '2'), row('4', 'FIN')]
const texts = (record: RecordData) => [String(record.values.code), String(record.values.name)]
const codes = (nodes: { record: RecordData }[]) => nodes.map((n) => n.record.values.code)

describe('record-tree', () => {
  it('按上级组树，上级缺失或指向自己的当根', () => {
    const tree = buildRecordTree(
      [...rows, row('9', 'LOST', 'gone'), row('8', 'SELF', '8')],
      'parentId',
    )

    expect(codes(tree)).toEqual(['RAW', 'FIN', 'LOST', 'SELF'])
    expect(codes(tree[0]!.children)).toEqual(['STEEL'])
    expect(codes(tree[0]!.children[0]!.children)).toEqual(['BAR'])
  })

  it('过滤保留命中项的上级路径，命中项保留全部下级', () => {
    const tree = buildRecordTree(rows, 'parentId')

    const byLeaf = filterRecordTree(tree, 'bar', texts)
    expect(codes(byLeaf)).toEqual(['RAW'])
    expect(codes(byLeaf[0]!.children[0]!.children)).toEqual(['BAR'])

    const byParent = filterRecordTree(tree, 'steel', texts)
    expect(codes(byParent[0]!.children[0]!.children)).toEqual(['BAR'])

    expect(filterRecordTree(tree, ' ', texts)).toHaveLength(2)
    expect(filterRecordTree(tree, '没有', texts)).toEqual([])
  })
})
