import { watchEffect, ref, type Directive, type Ref, type WatchHandle } from 'vue'

import { usePermissionStore } from '@/platform/permission/permission.store'

/** `v-permission` 的取值：一个权限码，或一组权限码（满足任意一项即显示） */
export type PermissionValue = string | readonly string[]

interface Binding {
  required: Ref<PermissionValue>
  display: string
  stop: WatchHandle
}

const bindings = new WeakMap<HTMLElement, Binding>()

/**
 * 按钮级权限（规范 07 §6）：`v-permission="'basedata.bom.activate'"`。
 * 没有权限（或权限尚未加载）时隐藏元素；权限变化时即时响应。
 * 隐藏用 `display: none` 并在恢复时还原原值，不移除节点，避免与组件的更新冲突。
 */
export const vPermission: Directive<HTMLElement, PermissionValue> = {
  mounted(el, binding) {
    const store = usePermissionStore()
    const required = ref<PermissionValue>(binding.value)
    const state: Binding = {
      required,
      display: el.style.display,
      stop: watchEffect(() => {
        el.style.display = store.canAny(required.value) ? state.display : 'none'
      }),
    }
    bindings.set(el, state)
  },
  updated(el, binding) {
    const state = bindings.get(el)
    if (state) {
      state.required.value = binding.value
    }
  },
  unmounted(el) {
    bindings.get(el)?.stop()
    bindings.delete(el)
  },
}
