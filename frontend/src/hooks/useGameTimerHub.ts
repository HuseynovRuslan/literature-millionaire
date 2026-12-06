import { useEffect, useRef, useState } from 'react'
import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr'

export interface GameTimerTick {
  sessionId: string
  questionId: number
  questionNumber: number
  totalSeconds: number
  remainingMs: number
  serverUtcNow: string
  expiresAtUtc: string
  isExpired: boolean
}

export interface GameQuestionExpired {
  sessionId: string
  questionId: number
  questionNumber: number
  serverUtcNow: string
}

export type TimerSyncMode = 'connecting' | 'live' | 'reconnecting' | 'fallback'

interface AnchoredTick {
  sessionId: string
  remainingMs: number
  receivedAtPerfMs: number
}

function buildHubUrl(): string {
  const base = (import.meta.env.VITE_API_BASE_URL || '').replace(/\/+$/, '')
  return `${base}/api/hubs/game`
}

/**
 * Subscribes to the backend's SignalR GameTimerHub for the active session.
 * Anchors each server `remainingMs` tick to monotonic `performance.now()` so client clock skew never
 * distorts the countdown, while smoothly interpolating at 100ms and falling back cleanly to the REST
 * deadline if WebSocket/SignalR drops.
 */
export function useGameTimerHub({
  active,
  sessionId,
  questionId,
  fallbackExpiresAtUtc,
  onServerExpired,
}: {
  active: boolean
  sessionId: string | null
  questionId: number | null
  fallbackExpiresAtUtc: string | null
  onServerExpired?: (questionId: number) => void
}) {
  const [syncMode, setSyncMode] = useState<TimerSyncMode>('fallback')
  const [tickNow, setTickNow] = useState(() => performance.now())
  const anchorRef = useRef<AnchoredTick | null>(null)
  const onExpiredRef = useRef(onServerExpired)
  onExpiredRef.current = onServerExpired

  // Keep anchored tick across questions: the 60-second clock is shared across the entire quiz session.
  useEffect(() => {
    if (anchorRef.current && anchorRef.current.sessionId !== sessionId) {
      anchorRef.current = null
    }
  }, [sessionId])

  // Smooth local interpolation timer (100ms) while playing.
  useEffect(() => {
    if (!active) return
    const id = window.setInterval(() => setTickNow(performance.now()), 100)
    return () => window.clearInterval(id)
  }, [active])

  // SignalR connection lifecycle scoped to the active session.
  useEffect(() => {
    if (!active || !sessionId) {
      setSyncMode('fallback')
      anchorRef.current = null
      return
    }

    let disposed = false
    setSyncMode('connecting')

    const connection: HubConnection = new HubConnectionBuilder()
      .withUrl(buildHubUrl())
      .withAutomaticReconnect([0, 1000, 2000, 4000])
      .configureLogging(LogLevel.Warning)
      .build()

    connection.on('TimerSync', (tick: GameTimerTick) => {
      if (disposed || tick.sessionId !== sessionId) return
      anchorRef.current = {
        sessionId: tick.sessionId,
        remainingMs: Math.max(0, tick.remainingMs),
        receivedAtPerfMs: performance.now(),
      }
      setSyncMode('live')
      setTickNow(performance.now())
    })

    connection.on('QuestionExpired', (evt: GameQuestionExpired) => {
      if (disposed || evt.sessionId !== sessionId) return
      anchorRef.current = {
        sessionId: evt.sessionId,
        remainingMs: 0,
        receivedAtPerfMs: performance.now(),
      }
      setTickNow(performance.now())
      onExpiredRef.current?.(evt.questionId)
    })

    connection.on('SessionEnded', () => {
      if (disposed) return
      setSyncMode('fallback')
    })

    connection.onreconnecting(() => {
      if (!disposed) setSyncMode('reconnecting')
    })

    connection.onreconnected(() => {
      if (disposed) return
      setSyncMode('live')
      void connection.invoke('JoinSession', sessionId).catch(() => {
        if (!disposed) setSyncMode('fallback')
      })
    })

    connection.onclose(() => {
      if (!disposed) setSyncMode('fallback')
    })

    connection
      .start()
      .then(() => {
        if (disposed) return
        return connection.invoke('JoinSession', sessionId)
      })
      .then(() => {
        if (!disposed) setSyncMode('live')
      })
      .catch(() => {
        if (!disposed) setSyncMode('fallback')
      })

    return () => {
      disposed = true
      anchorRef.current = null
      if (connection.state === HubConnectionState.Connected) {
        void connection.invoke('LeaveSession', sessionId).catch(() => undefined).finally(() => {
          void connection.stop()
        })
      } else {
        void connection.stop()
      }
    }
  }, [active, sessionId])

  const anchor = anchorRef.current
  let remainingMs: number
  if (anchor && sessionId !== null && anchor.sessionId === sessionId) {
    const elapsed = Math.max(0, tickNow - anchor.receivedAtPerfMs)
    remainingMs = Math.max(0, anchor.remainingMs - elapsed)
  } else if (fallbackExpiresAtUtc) {
    remainingMs = Math.max(0, Date.parse(fallbackExpiresAtUtc) - Date.now())
  } else {
    remainingMs = Infinity
  }

  void questionId
  return { remainingMs, syncMode }
}
