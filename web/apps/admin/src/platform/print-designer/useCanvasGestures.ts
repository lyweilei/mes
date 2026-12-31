// 画布的指针手势与键盘操作（FE-321）：拖动 / 缩放 / 线条端点 / 框选（含吸附参考线），方向键微调与常用快捷键。
// 拖动过程只更新版面（不记历史），手势结束才记一步撤销。
import type { PrintElementV2 } from '@mes/api-client'
import { onBeforeUnmount, ref, type Ref } from 'vue'

import {
  boundsOf,
  elementsInRect,
  moveElements,
  moveLineEnd,
  resizeElement,
  snapMove,
  unionBounds,
  type Guide,
  type Handle,
  type Rect,
} from './layout-ops'
import type { Designer } from './useDesigner'

const SNAP_PX = 6

export function useCanvasGestures(
  designer: Designer,
  paper: Ref<HTMLElement | null>,
  root: Ref<HTMLElement | null>,
  onBand: (band: null) => void,
) {
  const ppm = designer.pxPerMm
  const single = designer.single
  const guides = ref<Guide[]>([])
  const marquee = ref<Rect | null>(null)
  const emit = (_name: 'band', value: null): void => onBand(value)

  type Session =
    | { kind: 'move'; x: number; y: number; base: PrintElementV2[]; ids: string[]; moved: boolean }
    | {
        kind: 'resize'
        x: number
        y: number
        base: PrintElementV2[]
        id: string
        handle: Handle
        moved: boolean
      }
    | { kind: 'line'; base: PrintElementV2[]; id: string; end: 0 | 1; moved: boolean }
    | { kind: 'marquee'; origin: { x: number; y: number }; additive: boolean }

  let session: Session | null = null

  function toMm(event: PointerEvent): { x: number; y: number } {
    const rect = paper.value!.getBoundingClientRect()
    return { x: (event.clientX - rect.left) / ppm.value, y: (event.clientY - rect.top) / ppm.value }
  }

  function listen(): void {
    window.addEventListener('pointermove', onMove)
    window.addEventListener('pointerup', onUp, { once: true })
  }

  function onMove(event: PointerEvent): void {
    if (!session) {
      return
    }
    const area = designer.area.value
    if (session.kind === 'move') {
      const dx = (event.clientX - session.x) / ppm.value
      const dy = (event.clientY - session.y) / ppm.value
      session.moved ||= Math.abs(dx) + Math.abs(dy) > 0.2
      const moving = new Set(session.ids)
      const group = unionBounds(session.base.filter((element) => moving.has(element.id)))
      let fix = { dx: 0, dy: 0, guides: [] as Guide[] }
      if (group && !event.altKey) {
        const others = session.base.filter((element) => !moving.has(element.id)).map(boundsOf)
        fix = snapMove(
          { ...group, x: group.x + dx, y: group.y + dy },
          others,
          area,
          SNAP_PX / ppm.value,
        )
      }
      guides.value = fix.guides
      designer.setElements(
        moveElements(session.base, session.ids, dx + fix.dx, dy + fix.dy, area),
        false,
      )
    } else if (session.kind === 'resize') {
      const dx = (event.clientX - session.x) / ppm.value
      const dy = (event.clientY - session.y) / ppm.value
      session.moved = true
      const id = session.id
      const target = session.base.find((element) => element.id === id)!
      const keep = event.shiftKey || (target.type === 'image' && target.keepRatio === true)
      const next = resizeElement(target, session.handle, dx, dy, area, keep)
      designer.setElements(
        session.base.map((element) => (element.id === next.id ? next : element)),
        false,
      )
    } else if (session.kind === 'line') {
      session.moved = true
      const id = session.id
      const target = session.base.find((element) => element.id === id)!
      const next = moveLineEnd(target, session.end, toMm(event), area)
      designer.setElements(
        session.base.map((element) => (element.id === next.id ? next : element)),
        false,
      )
    } else {
      const now = toMm(event)
      marquee.value = {
        x: Math.min(session.origin.x, now.x),
        y: Math.min(session.origin.y, now.y),
        width: Math.abs(now.x - session.origin.x),
        height: Math.abs(now.y - session.origin.y),
      }
    }
  }

  function onUp(): void {
    window.removeEventListener('pointermove', onMove)
    const done = session
    session = null
    guides.value = []
    if (!done) {
      return
    }
    if (done.kind === 'marquee') {
      const box = marquee.value
      marquee.value = null
      if (box && (box.width > 0.5 || box.height > 0.5)) {
        const hit = elementsInRect(designer.elements.value, box)
        designer.selection.value = done.additive
          ? [...new Set([...designer.selection.value, ...hit])]
          : hit
      }
      return
    }
    if (done.moved) {
      designer.commit()
    }
  }

  function onElementDown(event: PointerEvent, element: PrintElementV2): void {
    if (event.button !== 0) {
      return
    }
    emit('band', null)
    designer.select(element.id, event.shiftKey)
    root.value?.focus()
    if (event.shiftKey || !designer.selection.value.includes(element.id) || element.locked) {
      return
    }
    session = {
      kind: 'move',
      x: event.clientX,
      y: event.clientY,
      base: designer.elements.value,
      ids: [...designer.selection.value],
      moved: false,
    }
    listen()
  }

  function onHandleDown(event: PointerEvent, handle: Handle): void {
    const element = single.value
    if (!element || element.locked || event.button !== 0) {
      return
    }
    event.stopPropagation()
    session = {
      kind: 'resize',
      x: event.clientX,
      y: event.clientY,
      base: designer.elements.value,
      id: element.id,
      handle,
      moved: false,
    }
    listen()
  }

  function onLineEndDown(event: PointerEvent, end: 0 | 1): void {
    const element = single.value
    if (!element || element.locked || event.button !== 0) {
      return
    }
    event.stopPropagation()
    session = { kind: 'line', base: designer.elements.value, id: element.id, end, moved: false }
    listen()
  }

  function onPaperDown(event: PointerEvent): void {
    if (event.button !== 0 || event.target !== paper.value) {
      return
    }
    root.value?.focus()
    emit('band', null)
    if (!event.shiftKey) {
      designer.select(null)
    }
    session = { kind: 'marquee', origin: toMm(event), additive: event.shiftKey }
    listen()
  }

  onBeforeUnmount(() => {
    window.removeEventListener('pointermove', onMove)
    window.removeEventListener('pointerup', onUp)
  })

  function onKeydown(event: KeyboardEvent): void {
    const target = event.target as HTMLElement
    if (target.closest('input, textarea, select, [contenteditable="true"]')) {
      return
    }
    const mod = event.ctrlKey || event.metaKey
    const step = event.shiftKey ? 10 : 1
    const handled = (): void => event.preventDefault()
    switch (event.key) {
      case 'ArrowLeft':
        handled()
        designer.nudge(-step, 0)
        break
      case 'ArrowRight':
        handled()
        designer.nudge(step, 0)
        break
      case 'ArrowUp':
        handled()
        designer.nudge(0, -step)
        break
      case 'ArrowDown':
        handled()
        designer.nudge(0, step)
        break
      case 'Delete':
      case 'Backspace':
        handled()
        designer.remove()
        break
      case 'Escape':
        designer.select(null)
        break
      default:
        if (!mod) return
        switch (event.key.toLowerCase()) {
          case 'c':
            handled()
            designer.copy()
            break
          case 'v':
            handled()
            designer.paste()
            break
          case 'd':
            handled()
            designer.duplicate()
            break
          case 'a':
            handled()
            designer.selectAll()
            break
          case 'z':
            handled()
            if (event.shiftKey) designer.redo()
            else designer.undo()
            break
          case 'y':
            handled()
            designer.redo()
            break
        }
    }
  }
  return { guides, marquee, onElementDown, onHandleDown, onLineEndDown, onPaperDown, onKeydown }
}
