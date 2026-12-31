import { useEffect, useState } from 'react'
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import { Button } from '@/components/ui/button'
import { widgetsCollection } from '@/db/collections'
import type { Widget } from '@/lib/api'
import { authHeaders } from '@/lib/auth'

/** 1 s, 2 s, 4 s ... then every 30 s. SignalR's own default gives up after four tries and leaves the list stale. */
export function reconnectDelay(previousRetryCount: number): number {
  return Math.min(1000 * 2 ** previousRetryCount, 30_000)
}

/**
 * Keeps the list current while it is on screen: refetches when the API says a widget changed. The message carries an
 * id, never the data, so the API stays the only source of it. Where the API has live updates off (a deployment, or the
 * API run without the AppHost) the page simply loads as before.
 */
export function useLiveWidgets(): void {
  useEffect(() => {
    let left = false
    const refetch = () => void widgetsCollection.utils.refetch()
    const connection = new HubConnectionBuilder()
      .withUrl('/api/hubs/widgets')
      .withAutomaticReconnect({ nextRetryDelayInMilliseconds: (retry) => reconnectDelay(retry.previousRetryCount) })
      .configureLogging(LogLevel.None)
      .build()

    connection.on('WidgetChanged', refetch)
    // Whatever changed while disconnected, or between the first load and the connection, was never announced here.
    connection.onreconnected(refetch)
    connection.start().then(refetch, () => {
      if (!left) console.info('Live updates are off: the API did not accept the connection.')
    })

    return () => {
      left = true
      void connection.stop()
    }
  }, [])
}

/** The sample write: one fewer, one more. Every other open list follows. */
export function WidgetQuantity({ widget }: { widget: Widget }) {
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function save(quantity: number) {
    setSaving(true)
    setError(null)
    try {
      const response = await fetch(`/api/Widgets/${widget.id}/quantity`, {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json', ...(await authHeaders()) },
        body: JSON.stringify({ quantity }),
      })
      if (response.status === 401) throw new Error('Sign in to change this.')
      if (!response.ok) throw new Error(`Not saved: the API answered ${response.status}.`)
      await widgetsCollection.utils.refetch()
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : String(failure))
    } finally {
      setSaving(false)
    }
  }

  return (
    <div className="flex items-center gap-2">
      <Button
        variant="secondary"
        aria-label={`One fewer ${widget.name}`}
        disabled={saving || widget.quantity === 0}
        onClick={() => void save(widget.quantity - 1)}
      >
        −
      </Button>
      <Button
        variant="secondary"
        aria-label={`One more ${widget.name}`}
        disabled={saving}
        onClick={() => void save(widget.quantity + 1)}
      >
        +
      </Button>
      {error && (
        <p role="alert" className="text-sm text-content">
          {error}
        </p>
      )}
    </div>
  )
}
