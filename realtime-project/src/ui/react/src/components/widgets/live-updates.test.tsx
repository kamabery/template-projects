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
const stateWhenReady = vi.hoisted(() => vi.fn())

vi.mock('@microsoft/signalr', () => ({
  LogLevel: { None: 6 },
  HubConnectionBuilder: class {
    withUrl = () => this
    withAutomaticReconnect = () => this
    configureLogging = () => this
    build = () => hub
  },
}))
vi.mock('@/db/collections', () => ({ widgetsCollection: { stateWhenReady, utils: { refetch } } }))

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
  stateWhenReady.mockResolvedValue(undefined)
})

afterEach(() => {
  cleanup()
  vi.clearAllMocks()
  vi.unstubAllGlobals()
  vi.useRealTimers()
})

describe('useLiveWidgets', () => {
  it('refetches once connected, on a change, and after a reconnect', async () => {
    await act(async () => void render(<Page />))
    expect(refetch).toHaveBeenCalledTimes(1)

    const [event, changed] = hub.on.mock.calls[0]
    expect(event).toBe('WidgetChanged')
    await act(async () => changed({ id: 3, change: 'updated' }))
    expect(refetch).toHaveBeenCalledTimes(2)

    await act(async () => hub.onreconnected.mock.calls[0][0]())
    expect(refetch).toHaveBeenCalledTimes(3)
  })

  it('leaves the page alone when the API has live updates off', async () => {
    vi.useFakeTimers()
    // SignalR's own words for a hub that is not mapped: it drops the status and keeps only this text.
    hub.start.mockRejectedValue(
      new Error("Failed to complete negotiation with the server: Error: Not Found: Status code '404'"),
    )
    const info = vi.spyOn(console, 'info').mockImplementation(() => {})

    await act(async () => void render(<Page />))
    await act(async () => void (await vi.advanceTimersByTimeAsync(60_000)))

    expect(hub.start).toHaveBeenCalledOnce()
    expect(refetch).not.toHaveBeenCalled()
    expect(info).toHaveBeenCalledOnce()
  })

  it('keeps trying when the API is down as the page opens', async () => {
    vi.useFakeTimers()
    hub.start.mockRejectedValueOnce(new Error("Status code '500'")).mockRejectedValueOnce(new Error("Status code '500'"))

    await act(async () => void render(<Page />))
    expect(refetch).not.toHaveBeenCalled()
    await act(async () => void (await vi.advanceTimersByTimeAsync(3000)))

    expect(hub.start).toHaveBeenCalledTimes(3)
    expect(refetch).toHaveBeenCalledOnce()
  })

  it('stops trying when the page is left', async () => {
    vi.useFakeTimers()
    hub.start.mockRejectedValue(new Error("Status code '500'"))

    await act(async () => void render(<Page />))
    cleanup()
    await vi.advanceTimersByTimeAsync(60_000)

    expect(hub.start).toHaveBeenCalledOnce()
  })

  it('lets a refetch finish, then runs one more for everything that changed meanwhile', async () => {
    await act(async () => void render(<Page />))
    refetch.mockClear()
    let finish = () => {}
    refetch.mockReturnValueOnce(new Promise<void>((resolve) => (finish = resolve)))
    const changed = hub.on.mock.calls[0][1]

    await act(async () => changed({ id: 1, change: 'updated' }))
    await act(async () => [2, 3].forEach((id) => changed({ id, change: 'updated' })))
    expect(refetch).toHaveBeenCalledOnce()
    await act(async () => finish())

    expect(refetch).toHaveBeenCalledTimes(2)
  })

  it('waits for the first load, which a refetch would only join', async () => {
    let loaded = () => {}
    stateWhenReady.mockReturnValueOnce(new Promise<void>((resolve) => (loaded = resolve)))

    await act(async () => void render(<Page />))
    expect(refetch).not.toHaveBeenCalled()
    await act(async () => loaded())

    expect(refetch).toHaveBeenCalledOnce()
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
