import type { components } from './api.generated'

export type AuthConfig = components['schemas']['AuthConfig']

/** Not an answer from the API, but from a proxy whose API is starting, or an API that is not ready yet. */
const isStarting = (status: number) => status >= 500 || status === 408 || status === 429

/**
 * What the API says about signing in, or null when it cannot be had. An API that scaled to zero fails its first
 * requests while it wakes, so for `waitMs` they are made again: one failed request must not mean "no sign-in".
 */
export async function fetchAuthConfig({ waitMs, retryMs = 2000, onWaiting }: {
  waitMs: number
  retryMs?: number
  /** Called once, at the first failed request that will be made again. */
  onWaiting?: () => void
}): Promise<AuthConfig | null> {
  const until = Date.now() + waitMs
  for (let failures = 0; ; failures++) {
    try {
      const response = await fetch('/api/auth/config', { headers: { Accept: 'application/json' } })
      if (response.ok) return (await response.json()) as AuthConfig
      if (!isStarting(response.status)) return null
    } catch {
      // Not reachable yet, or an answer that is not JSON: the same as starting.
    }
    if (Date.now() + retryMs > until) return null
    if (failures === 0) onWaiting?.()
    await new Promise((resolve) => setTimeout(resolve, retryMs))
  }
}

/** Says so in index.html's start-up message, which stands until React's first render. */
export function sayWaking(): void {
  const status = document.querySelector('#root [role="status"]')
  if (status) status.textContent = 'Waking up the server…'
}
