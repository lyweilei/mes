export const DEVICE_ID_STORAGE_KEY = 'mes.device_id'

/**
 * 设备标识（请求头 `X-Device-Id`）：首次使用时生成并持久化，只用于后端按设备限流（ADR 0008 #19）。
 */
export function getOrCreateDeviceId(storage: Storage, key = DEVICE_ID_STORAGE_KEY): string {
  const existing = storage.getItem(key)
  if (existing) {
    return existing
  }
  const created = crypto.randomUUID()
  storage.setItem(key, created)
  return created
}
