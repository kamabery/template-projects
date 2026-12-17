import { describe, expect, it } from 'vitest'
import indexHtml from '../index.html?raw'

// main.tsx renders only after initAuth, which waits on the API. An API scaled to zero takes about
// 40 s to answer, so an empty #root is a blank page for that long. The message is static HTML,
// shown at once and replaced by React's first render.
describe('index.html', () => {
  it('shows a status message in #root until React renders', () => {
    const root = indexHtml.match(/<div id="root">([\s\S]*?)<\/div>\s*<script/)

    expect(root).not.toBeNull()
    expect(root![1]).toMatch(/role="status"/)
    expect(root![1]).toMatch(/Starting/)
  })
})
