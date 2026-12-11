/** 登录会话的令牌（ADR 0008：访问令牌 15 分钟，刷新令牌即会话，固定 7 天） */
export interface SessionTokens {
  accessToken: string
  refreshToken: string
  /** 访问令牌到期时刻（毫秒时间戳，按本机时钟换算自 `expires_in`） */
  accessTokenExpiresAt: number
}

/** 令牌存储：同一浏览器的各个标签页共用一份 */
export interface TokenStore {
  read(): SessionTokens | null
  write(tokens: SessionTokens): void
  clear(): void
}

export const TOKEN_STORAGE_KEY = 'mes.auth.session'

function isSessionTokens(value: unknown): value is SessionTokens {
  if (typeof value !== 'object' || value === null) {
    return false
  }
  const candidate = value as Partial<Record<keyof SessionTokens, unknown>>
  return (
    typeof candidate.accessToken === 'string' &&
    typeof candidate.refreshToken === 'string' &&
    typeof candidate.accessTokenExpiresAt === 'number'
  )
}

/**
 * 基于 Web Storage 的令牌存储。后台端用 localStorage：关闭浏览器后 7 天内仍免登录（PRD F-A05）。
 * 内容损坏时视为未登录并清掉。
 */
export function createStorageTokenStore(storage: Storage, key = TOKEN_STORAGE_KEY): TokenStore {
  return {
    read() {
      const raw = storage.getItem(key)
      if (raw === null) {
        return null
      }
      try {
        const parsed: unknown = JSON.parse(raw)
        if (isSessionTokens(parsed)) {
          return parsed
        }
      } catch {
        // 落到下面清除
      }
      storage.removeItem(key)
      return null
    },
    write(tokens) {
      storage.setItem(key, JSON.stringify(tokens))
    },
    clear() {
      storage.removeItem(key)
    },
  }
}
