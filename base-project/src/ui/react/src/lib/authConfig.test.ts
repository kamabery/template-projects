// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from 'vitest'
import { fetchAuthConfig, sayWaking } from './authConfig'

const on = { enabled: true, authority: 'https://login', clientId: 'c', scope: 'openid' }
const answers = (...replies: Array<() => Promise<Response>>) => {
  const fetch = vi.fn(() => (replies.length > 1 ? replies.shift()! : replies[0])())
  vi.stubGlobal('fetch', fetch)
  return fetch
}
const ok = async () => Response.json(on)
const asleep = async () => new Response('', { status: 503 })
const unreachable = async () => {
  throw new TypeError('Failed to fetch')
}

afterEach(() => vi.unstubAllGlobals())

// A preview's API scales to zero. The first visitor's one request failed, and the page said there was no
// sign-in until it was reloaded (J-070).
describe('fetchAuthConfig', () => {
  it('asks again while the API wakes, and says once that it is waiting', async () => {
    const fetch = answers(asleep, unreachable, ok)
    const onWaiting = vi.fn()

    expect(await fetchAuthConfig({ waitMs: 5000, retryMs: 1, onWaiting })).toEqual(on)
    expect(fetch).toHaveBeenCalledTimes(3)
    expect(onWaiting).toHaveBeenCalledTimes(1)
  })

  it('says nothing when the API answers at once', async () => {
    answers(ok)
    const onWaiting = vi.fn()

    expect(await fetchAuthConfig({ waitMs: 5000, onWaiting })).toEqual(on)
    expect(onWaiting).not.toHaveBeenCalled()
  })

  it('gives up when the time is over, so an API that is down does not hold the page', async () => {
    const fetch = answers(unreachable)

    expect(await fetchAuthConfig({ waitMs: 30, retryMs: 5 })).toBeNull()
    expect(fetch.mock.calls.length).toBeGreaterThan(1)
  })

  it('does not ask again when the API is awake and says no', async () => {
    const fetch = answers(async () => new Response('', { status: 404 }))

    expect(await fetchAuthConfig({ waitMs: 5000, retryMs: 1 })).toBeNull()
    expect(fetch).toHaveBeenCalledTimes(1)
  })
})

describe('sayWaking', () => {
  it('replaces the start-up message', () => {
    document.body.innerHTML = '<div id="root"><p role="status">Starting…</p></div>'
    sayWaking()
    expect(document.querySelector('#root [role="status"]')!.textContent).toBe('Waking up the server…')
  })
})
