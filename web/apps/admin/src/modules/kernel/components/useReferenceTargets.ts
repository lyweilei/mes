import type { ReferenceTargetDto } from '@mes/api-client'
import { ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { notifyError } from '@/platform/api/errors'

/** 可被引用字段指向的业务对象（BE-110）：需要时取一次并缓存；显示名为资源键 `object.<对象代码>`，没有则显示代码 */
export function useReferenceTargets() {
  const { t, te } = useI18n()
  const api = useApi()
  const targets = shallowRef<ReferenceTargetDto[]>([])
  const loaded = ref(false)

  async function load(): Promise<void> {
    if (loaded.value) {
      return
    }
    try {
      targets.value = await api.kernel.listReferenceTargets()
      loaded.value = true
    } catch (error) {
      notifyError(error, t)
    }
  }

  const label = (code: string): string => (te(`object.${code}`) ? t(`object.${code}`) : code)

  return { targets, load, label }
}
