import { getToken } from './request'

type RefreshHandler = (payload?: unknown) => void
type StatusHandler = (connected: boolean) => void

const refreshHandlers = new Set<RefreshHandler>()
const statusHandlers = new Set<StatusHandler>()

let controller: AbortController | null = null
let reconnectTimer: ReturnType<typeof setTimeout> | null = null
let retryDelay = 2000
let started = false
let connected = false

function emitStatus(value: boolean) {
  connected = value
  statusHandlers.forEach((handler) => handler(value))
}

function emitRefresh(payload?: unknown) {
  refreshHandlers.forEach((handler) => handler(payload))
}

function handleBlock(block: string) {
  let event = 'message'
  const dataLines: string[] = []
  for (const line of block.split('\n')) {
    if (line.startsWith('event:')) event = line.slice(6).trim()
    else if (line.startsWith('data:')) dataLines.push(line.slice(5).trim())
  }
  if (event !== 'refresh') return

  let payload: unknown = dataLines.join('\n')
  try {
    payload = JSON.parse(String(payload))
  } catch {
    // 非 JSON 事件按普通刷新信号处理
  }
  // 首连事件只表示连接成功，页面挂载时已有初始请求，无需重复刷新
  if (payload && typeof payload === 'object' && (payload as { type?: string }).type === 'connected') return
  emitRefresh(payload)
}

async function connect() {
  if (!started) return
  const token = getToken()
  if (!token) return

  controller = new AbortController()
  try {
    const res = await fetch('/api/dashboard/stream', {
      method: 'GET',
      headers: {
        Authorization: `Bearer ${token}`,
        Accept: 'text/event-stream'
      },
      cache: 'no-store',
      signal: controller.signal
    })

    if (res.status === 401 || res.status === 403) {
      // 登录过期或权限失效交给常规 Axios 请求处理，不再无限重连
      emitStatus(false)
      started = false
      return
    }
    if (!res.ok || !res.body) throw new Error(`SSE ${res.status}`)

    emitStatus(true)
    retryDelay = 2000

    const reader = res.body.getReader()
    const decoder = new TextDecoder()
    let buffer = ''

    while (started) {
      const { done, value } = await reader.read()
      if (done) break
      buffer += decoder.decode(value, { stream: true }).replace(/\r\n/g, '\n')
      let boundary = buffer.indexOf('\n\n')
      while (boundary >= 0) {
        const block = buffer.slice(0, boundary)
        buffer = buffer.slice(boundary + 2)
        handleBlock(block)
        boundary = buffer.indexOf('\n\n')
      }
    }
  } catch (err) {
    if (!started || (err as Error).name === 'AbortError') return
  }

  if (!started) return
  emitStatus(false)
  reconnectTimer = setTimeout(() => {
    retryDelay = Math.min(Math.round(retryDelay * 1.6), 30000)
    reconnectTimer = null
    void connect()
  }, retryDelay)
}

function startStream() {
  if (started) return
  started = true
  void connect()
}

function stopStream() {
  started = false
  if (reconnectTimer) {
    clearTimeout(reconnectTimer)
    reconnectTimer = null
  }
  controller?.abort()
  controller = null
  emitStatus(false)
}

/**
 * 订阅报销看板实时刷新信号（同一标签页共享一条 SSE 连接）。
 * 返回取消订阅函数；当页面组件全部取消订阅后自动断开连接。
 */
export function subscribeRealtime(onRefresh: RefreshHandler, onStatus?: StatusHandler): () => void {
  refreshHandlers.add(onRefresh)
  if (onStatus) {
    statusHandlers.add(onStatus)
    onStatus(connected)
  }
  startStream()

  return () => {
    refreshHandlers.delete(onRefresh)
    if (onStatus) statusHandlers.delete(onStatus)
    if (refreshHandlers.size === 0 && statusHandlers.size === 0) {
      stopStream()
    }
  }
}

/** 本地操作（如标记通知已读）后立即刷新同页其他订阅组件，无需等待服务端广播绕一圈 */
export function triggerLocalRefresh(payload?: unknown) {
  emitRefresh(payload)
}
