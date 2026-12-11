import { describe, expect, it } from 'vitest'

import { getOrCreateDeviceId } from './device-id'
import { MemoryStorage } from './test-memory-storage'
import { createStorageTokenStore, TOKEN_STORAGE_KEY } from './token-store'

const tokens = { accessToken: 'a', refreshToken: 'r', accessTokenExpiresAt: 1000 }

describe('createStorageTokenStore', () => {
  it('写入后可读回，清除后为空', () => {
    const store = createStorageTokenStore(new MemoryStorage())
    expect(store.read()).toBeNull()
    store.write(tokens)
    expect(store.read()).toEqual(tokens)
    store.clear()
    expect(store.read()).toBeNull()
  })

  it.each(['not json', '{"accessToken":"a"}', 'null'])('内容损坏（%s）视为未登录并清掉', (raw) => {
    const storage = new MemoryStorage()
    storage.setItem(TOKEN_STORAGE_KEY, raw)
    expect(createStorageTokenStore(storage).read()).toBeNull()
    expect(storage.getItem(TOKEN_STORAGE_KEY)).toBeNull()
  })
})

describe('getOrCreateDeviceId', () => {
  it('首次生成并持久化，之后保持不变', () => {
    const storage = new MemoryStorage()
    const first = getOrCreateDeviceId(storage)
    expect(first).toMatch(/^[0-9a-f-]{36}$/)
    expect(getOrCreateDeviceId(storage)).toBe(first)
  })
})
