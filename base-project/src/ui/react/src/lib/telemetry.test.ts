// @vitest-environment jsdom
import { context } from '@opentelemetry/api'
import { logs } from '@opentelemetry/api-logs'
import { ZoneContextManager } from '@opentelemetry/context-zone'
import { registerInstrumentations } from '@opentelemetry/instrumentation'
import {
  InMemoryLogRecordExporter,
  LoggerProvider,
  SimpleLogRecordProcessor,
} from '@opentelemetry/sdk-logs'
import {
  InMemorySpanExporter,
  type ReadableSpan,
  SimpleSpanProcessor,
  WebTracerProvider,
} from '@opentelemetry/sdk-trace-web'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import {
  createDocumentLoadInstrumentation,
  createUserInteractionInstrumentation,
  logError,
} from './telemetry'

describe('logError', () => {
  const exporter = new InMemoryLogRecordExporter()

  beforeEach(() => {
    logs.disable()
    logs.setGlobalLoggerProvider(
      new LoggerProvider({ processors: [new SimpleLogRecordProcessor({ exporter })] }),
    )
  })

  afterEach(() => {
    exporter.reset()
    logs.disable()
  })

  it('names the entity with the same keys the API logs, the id as a string', () => {
    logError('Saving the widget failed.', {
      entity: { type: 'Widget', id: 42 },
      related: [{ type: 'Tag', id: 3 }],
    })

    const [record] = exporter.getFinishedLogRecords()
    expect(record.body).toBe('Saving the widget failed.')
    expect(record.severityText).toBe('Error')
    expect(record.attributes).toEqual({
      'entity.type': 'Widget',
      'entity.id': '42',
      'entity.related': ['Tag:3'],
    })
  })

  it('leaves the id out for a list', () => {
    logError('Loading the widgets failed.', { entity: { type: 'Widget' } })

    const [record] = exporter.getFinishedLogRecords()
    expect(record.attributes).toEqual({ 'entity.type': 'Widget' })
  })

  it('logs with no entity at all', () => {
    logError('Something failed.')

    const [record] = exporter.getFinishedLogRecords()
    expect(record.attributes).toEqual({})
  })
})

describe('page-load spans', () => {
  let unregister = () => {}

  afterEach(() => {
    unregister()
    vi.restoreAllMocks()
    window.history.replaceState(null, '', '/')
  })

  /** Loads the page at `path` under the real instrumentation, and returns its two spans. */
  async function loadPageAt(path: string): Promise<Array<ReadableSpan>> {
    window.history.replaceState(null, '', path)

    // jsdom has no navigation timing, and without it the instrumentation makes no spans.
    const navigation = { fetchStart: 1, responseEnd: 2, loadEventEnd: 3 }
    vi.spyOn(performance, 'getEntriesByType').mockImplementation((type) =>
      type === 'navigation' ? [navigation as PerformanceNavigationTiming] : [],
    )

    const exporter = new InMemorySpanExporter()
    unregister = registerInstrumentations({
      tracerProvider: new WebTracerProvider({
        spanProcessors: [new SimpleSpanProcessor(exporter)],
      }),
      instrumentations: [createDocumentLoadInstrumentation()],
    })

    await vi.waitFor(() =>
      expect(exporter.getFinishedSpans().map((span) => span.name).sort()).toEqual([
        'documentFetch',
        'documentLoad',
      ]),
    )
    return exporter.getFinishedSpans()
  }

  it('page-load spans leave out the sign-in code and state', async () => {
    const spans = await loadPageAt('/?code=secret-code&state=secret-state')

    for (const span of spans) {
      const attributes = JSON.stringify(span.attributes)
      expect(attributes).not.toContain('secret-code')
      expect(attributes).not.toContain('secret-state')
    }
  })

  it('page-load spans keep the origin and path', async () => {
    const spans = await loadPageAt('/widgets?page=2#top')

    for (const span of spans) {
      expect(span.attributes['url.full']).toBe(`${window.location.origin}/widgets`)
    }
  })
})

describe('click spans', () => {
  let unregister = () => {}

  afterEach(() => {
    unregister()
    context.disable()
    document.body.replaceChildren()
    window.history.replaceState(null, '', '/')
  })

  /** Clicks a button at `path` under the real instrumentation, and returns the spans it made. */
  async function clickAt(path: string, onClick = () => {}): Promise<Array<ReadableSpan>> {
    window.history.replaceState(null, '', path)
    // As start() does: without it the click span is never the active one.
    context.setGlobalContextManager(new ZoneContextManager().enable())

    const exporter = new InMemorySpanExporter()
    unregister = registerInstrumentations({
      tracerProvider: new WebTracerProvider({
        spanProcessors: [new SimpleSpanProcessor(exporter)],
      }),
      instrumentations: [createUserInteractionInstrumentation()],
    })

    const button = document.createElement('button')
    document.body.append(button)
    button.addEventListener('click', onClick)
    button.click()

    await vi.waitFor(() => expect(exporter.getFinishedSpans()).not.toHaveLength(0))
    return exporter.getFinishedSpans()
  }

  function expectNoSignInCode(spans: Array<ReadableSpan>): void {
    for (const span of spans) {
      const recorded = JSON.stringify([span.name, span.attributes])
      expect(recorded).not.toContain('secret-code')
      expect(recorded).not.toContain('secret-state')
    }
  }

  it('click spans leave out the sign-in code and state', async () => {
    const spans = await clickAt('/?code=secret-code&state=secret-state')

    expect(spans.map((span) => span.attributes['event_type'])).toEqual(['click'])
    expectNoSignInCode(spans)
  })

  it('click spans keep the origin and path', async () => {
    const spans = await clickAt('/widgets?page=2#top')

    for (const span of spans) {
      expect(span.attributes['url.full']).toBe(`${window.location.origin}/widgets`)
    }
  })

  // The instrumentation renames the span after the new address when a click changes it.
  it('click spans that navigate are named after the path only', async () => {
    const spans = await clickAt('/?code=secret-code&state=secret-state', () =>
      window.history.pushState(null, '', `/widgets${window.location.search}#top`),
    )

    expect(spans.map((span) => span.name)).toEqual(['Navigation: /widgets'])
    expectNoSignInCode(spans)
  })
})
