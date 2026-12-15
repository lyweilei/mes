import type { BomExpandNode } from '@mes/api-client'

/** 展开结果的树节点（el-table 树形展示用） */
export interface BomTreeRow extends BomExpandNode {
  children: BomTreeRow[]
}

/**
 * 把展开结果（平铺节点，`parentKey` 指向父节点）还原为树。
 * 父节点缺失的节点当作根，保证后端返回何种顺序都不丢行；同一父节点下保持原有先后。
 */
export function buildBomTree(nodes: readonly BomExpandNode[]): BomTreeRow[] {
  const byKey = new Map<string, BomTreeRow>(
    nodes.map((node) => [node.key, { ...node, children: [] }]),
  )
  const roots: BomTreeRow[] = []
  for (const node of nodes) {
    const row = byKey.get(node.key)!
    const parent = node.parentKey ? byKey.get(node.parentKey) : undefined
    if (parent && parent !== row) {
      parent.children.push(row)
    } else {
      roots.push(row)
    }
  }
  return roots
}

/** 平铺视图：树的先序遍历（父在前、子紧随其后），层级由 `level` 列表达 */
export function flattenBomTree(roots: readonly BomTreeRow[]): BomExpandNode[] {
  const out: BomExpandNode[] = []
  const visit = (row: BomTreeRow) => {
    const { children, ...node } = row
    out.push(node)
    children.forEach(visit)
  }
  roots.forEach(visit)
  return out
}

/** 数量基数：正的十进制数（接口以字符串传输，前端不做浮点运算，只校验格式） */
export function isValidBaseQuantity(value: string): boolean {
  return /^\d{1,12}(\.\d{1,6})?$/.test(value) && /[1-9]/.test(value)
}

/** 取出字段级错误里的循环引用物料链；没有则返回 null */
export function circularPathOf(
  errors: readonly { code: string; args?: Record<string, unknown> | null }[] | undefined,
  code: string,
): string | null {
  const hit = errors?.find((error) => error.code === code)
  const path = hit?.args?.path
  return typeof path === 'string' ? path : null
}
