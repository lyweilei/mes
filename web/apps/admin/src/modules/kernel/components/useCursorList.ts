import { computed, ref, shallowRef } from 'vue'

interface Page<T> {
  items: T[]
  nextCursor?: string | null
}

/**
 * 游标分页列表（审批列表接口：limit + cursor，没有总数）：`reload` 从头取，`more` 追加下一页。
 * 并发的请求以最后一次为准，过期响应丢弃。
 */
export function useCursorList<T>(fetchPage: (cursor?: string) => Promise<Page<T>>) {
  const items = shallowRef<T[]>([])
  const nextCursor = ref<string | null>(null)
  const loading = ref(false)
  const failed = ref(false)
  let token = 0

  async function run(cursor: string | undefined, append: boolean): Promise<void> {
    const current = ++token
    loading.value = true
    failed.value = false
    try {
      const page = await fetchPage(cursor)
      if (current !== token) {
        return
      }
      items.value = append ? [...items.value, ...page.items] : page.items
      nextCursor.value = page.nextCursor ?? null
    } catch (error) {
      if (current === token) {
        failed.value = true
      }
      throw error
    } finally {
      if (current === token) {
        loading.value = false
      }
    }
  }

  return {
    items,
    loading,
    failed,
    hasMore: computed(() => nextCursor.value !== null),
    reload: () => run(undefined, false),
    more: () => (nextCursor.value ? run(nextCursor.value, true) : Promise.resolve()),
  }
}
