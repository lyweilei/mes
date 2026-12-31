// 撤销 / 重做（FE-321）：保存整份版面的快照（版面是不可变数据，快照不拷贝），最多 50 步。
// 一次拖动、一次属性输入只记一步：由调用方在手势结束时 `push`。

export const HISTORY_LIMIT = 50

export interface History<T> {
  /** 记下新的状态；与当前相同（引用相等）时忽略；会丢弃重做栈 */
  push(state: T): void
  /** 回到上一步；没有可撤销返回 `undefined` */
  undo(): T | undefined
  redo(): T | undefined
  readonly canUndo: boolean
  readonly canRedo: boolean
  /** 以新的初始状态重新开始（加载另一个模板时） */
  reset(state: T): void
}

export function createHistory<T>(initial: T, limit = HISTORY_LIMIT): History<T> {
  let stack: T[] = [initial]
  let cursor = 0

  return {
    push(state) {
      if (stack[cursor] === state) {
        return
      }
      stack = stack.slice(0, cursor + 1)
      stack.push(state)
      // 初始状态不占「步」：最多保留 limit 次可撤销
      if (stack.length > limit + 1) {
        stack.shift()
      }
      cursor = stack.length - 1
    },
    undo() {
      if (cursor === 0) {
        return undefined
      }
      cursor--
      return stack[cursor]
    },
    redo() {
      if (cursor >= stack.length - 1) {
        return undefined
      }
      cursor++
      return stack[cursor]
    },
    get canUndo() {
      return cursor > 0
    },
    get canRedo() {
      return cursor < stack.length - 1
    },
    reset(state) {
      stack = [state]
      cursor = 0
    },
  }
}
