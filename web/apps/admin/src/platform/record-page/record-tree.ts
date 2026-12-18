import type { RecordData } from '@mes/shared'

export interface RecordTreeNode {
  record: RecordData
  children: RecordTreeNode[]
}

function parentOf(record: RecordData, parentField: string): string | null {
  const value = record.values[parentField]
  return typeof value === 'string' && value !== '' ? value : null
}

/** 把平铺的记录按上级字段组树；上级不在列表里的按根节点处理，避免记录凭空消失。保持传入的顺序 */
export function buildRecordTree(
  records: readonly RecordData[],
  parentField: string,
): RecordTreeNode[] {
  const nodes = new Map<string, RecordTreeNode>(
    records.map((r) => [r.id, { record: r, children: [] }]),
  )
  const roots: RecordTreeNode[] = []
  for (const node of nodes.values()) {
    const parentId = parentOf(node.record, parentField)
    const parent = parentId === null ? undefined : nodes.get(parentId)
    // 自己当自己的上级（脏数据）也当根，避免从树上消失
    ;(parent && parent !== node ? parent.children : roots).push(node)
  }
  return roots
}

/** 按关键字过滤：命中的节点连同全部下级保留，其余只保留通向命中节点的上级路径 */
export function filterRecordTree(
  tree: readonly RecordTreeNode[],
  keyword: string,
  textsOf: (record: RecordData) => readonly string[],
): RecordTreeNode[] {
  const needle = keyword.trim().toLowerCase()
  if (needle === '') {
    return [...tree]
  }
  return tree.flatMap((node) => {
    const hit = textsOf(node.record).some((text) => text.toLowerCase().includes(needle))
    const children = filterRecordTree(node.children, needle, textsOf)
    if (hit) {
      return [{ record: node.record, children: node.children }]
    }
    return children.length > 0 ? [{ record: node.record, children }] : []
  })
}
