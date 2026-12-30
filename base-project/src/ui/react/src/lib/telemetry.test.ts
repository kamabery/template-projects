// @vitest-environment jsdom
import { logs } from '@opentelemetry/api-logs'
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
import { createDocumentLoadInstrumentation, logError } from './telemetry'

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
