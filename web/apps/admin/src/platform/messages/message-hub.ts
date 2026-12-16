import type { NotificationDto } from '@mes/api-client'
import { HubConnectionBuilder, HttpTransportType, LogLevel } from '@microsoft/signalr'
import type { InjectionKey } from 'vue'

/** 后端 SignalR 端点与推送事件名（Platform.Kernel.Notifications：NotificationEndpoints、RealtimeEvents） */
export const MESSAGE_HUB_URL = '/api/kernel/messages/hub'
export const MESSAGE_EVENT = 'notification'
/** 连接被服务端关闭（如令牌到期）后重连的间隔，逐次放大到上限 */
const RETRY_DELAYS_MS = [1_000, 3_000, 10_000, 30_000]

/** 推送载荷（后端 NotificationPushDto）：SignalR 不在 OpenAPI 文档里，类型在此手写，字段与后端保持一致 */
export interface NotificationPushDto {
  notification: NotificationDto
  unreadCount: number
}

export interface MessageHubHandlers {
  onPush(push: NotificationPushDto): void
  /** 首次连上与断线重连成功后调用：断线期间的推送不会补发，调用方据此重读未读数 */
  onConnected(): void
}

export interface MessageHub {
  start(): Promise<void>
  stop(): Promise<void>
}

export type MessageHubFactory = (handlers: MessageHubHandlers) => MessageHub

/** 测试替换用；默认由 {@link createMessageHubFactory} 按登录会话取令牌 */
export const MESSAGE_HUB_FACTORY: InjectionKey<MessageHubFactory> = Symbol('message-hub-factory')

/**
 * 消息推送连接。令牌每次建连时现取（会自动续期）；服务端因令牌到期关闭连接后，
 * 自动重连不会触发，这里在 onclose 中按退避间隔重新建连，直到调用 stop。
 */
export function createMessageHubFactory(
  getAccessToken: () => Promise<string | null>,
): MessageHubFactory {
  return (handlers) => {
    const connection = new HubConnectionBuilder()
      .withUrl(MESSAGE_HUB_URL, {
        accessTokenFactory: async () => (await getAccessToken()) ?? '',
        transport: HttpTransportType.WebSockets,
      })
      .withAutomaticReconnect(RETRY_DELAYS_MS)
      .configureLogging(LogLevel.None)
      .build()
    let stopped = false
    let timer: ReturnType<typeof setTimeout> | undefined

    connection.on(MESSAGE_EVENT, (push: NotificationPushDto) => handlers.onPush(push))
    connection.onreconnected(() => handlers.onConnected())
    connection.onclose(() => {
      if (!stopped) {
        void connect(0)
      }
    })

    async function connect(attempt: number): Promise<void> {
      if (stopped) {
        return
      }
      try {
        await connection.start()
        handlers.onConnected()
      } catch {
        const delay = RETRY_DELAYS_MS[Math.min(attempt, RETRY_DELAYS_MS.length - 1)]
        timer = setTimeout(() => void connect(attempt + 1), delay)
      }
    }

    return {
      start: () => connect(0),
      async stop() {
        stopped = true
        clearTimeout(timer)
        await connection.stop()
      },
    }
  }
}
