// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { Widget } from '@/lib/api'

const hub = vi.hoisted(() => ({
  on: vi.fn(),
  onreconnected: vi.fn(),
  start: vi.fn(),
  stop: vi.fn(),
}))
const refetch = vi.hoisted(() => vi.fn())

vi.mock('@microsoft/signalr', () => ({
  LogLevel: { None: 6 },
  HubConnectionBuilder: class {
    withUrl = () => this
    withAutomaticReconnect = () => this
    configureLogging = () => this
    build = () => hub
  },
}))
vi.mock('@/db/collections', () => ({ widgetsCollection: { utils: { refetch } } }))

import { WidgetQuantity, reconnectDelay, useLiveWidgets } from './live-updates'

const widget: Widget = { id: 3, name: 'Sprocket', quantity: 1, isLowStock: true, updatedOn: '2026-12-30' }

function Page() {
  useLiveWidgets()
  return null
}

beforeEach(() => {
  hub.start.mockResolvedValue(undefined)
  hub.stop.mockResolvedValue(undefined)
  refetch.mockResolvedValue(undefined)
})

afterEach(() => {
  cleanup()
  vi.clearAllMocks()
  vi.unstubAllGlobals()
})

describe('useLiveWidgets', () => {
  it('refetches once connected, on a change, and after a reconnect', async () => {
    await act(async () => void render(<Page />))
    expect(refetch).toHaveBeenCalledTimes(1)

    const [event, changed] = hub.on.mock.calls[0]
    expect(event).toBe('WidgetChanged')
    changed({ id: 3, change: 'updated' })
    expect(refetch).toHaveBeenCalledTimes(2)

    hub.onreconnected.mock.calls[0][0]()
    expect(refetch).toHaveBeenCalledTimes(3)
  })

  it('leaves the page alone when the API has live updates off', async () => {
    hub.start.mockRejectedValue(new Error('404'))
    const info = vi.spyOn(console, 'info').mockImplementation(() => {})

    await act(async () => void render(<Page />))

    expect(refetch).not.toHaveBeenCalled()
    expect(info).toHaveBeenCalledOnce()
  })

  it('disconnects when the page is left', async () => {
    await act(async () => void render(<Page />))
    cleanup()
    expect(hub.stop).toHaveBeenCalledOnce()
  })

  it('never stops retrying, at most 30 s apart', () => {
    expect([0, 1, 4, 5, 50].map(reconnectDelay)).toEqual([1000, 2000, 16_000, 30_000, 30_000])
  })
})

describe('WidgetQuantity', () => {
  it('saves one more, then refetches', async () => {
    const send = vi.fn().mockResolvedValue({ ok: true, status: 204 })
    vi.stubGlobal('fetch', send)
    render(<WidgetQuantity widget={widget} />)

    await act(async () => void fireEvent.click(screen.getByRole('button', { name: 'One more Sprocket' })))

    expect(send.mock.calls[0][0]).toBe('/api/Widgets/3/quantity')
    expect(JSON.parse(send.mock.calls[0][1].body)).toEqual({ quantity: 2 })
    expect(refetch).toHaveBeenCalledOnce()
  })

  it('says so when the write needs a sign-in', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 401 }))
    render(<WidgetQuantity widget={widget} />)

    await act(async () => void fireEvent.click(screen.getByRole('button', { name: 'One more Sprocket' })))

    expect(screen.getByRole('alert').textContent).toBe('Sign in to change this.')
  })

  it('cannot go below zero', () => {
    render(<WidgetQuantity widget={{ ...widget, quantity: 0 }} />)
    expect((screen.getByRole('button', { name: 'One fewer Sprocket' }) as HTMLButtonElement).disabled).toBe(true)
  })
})
