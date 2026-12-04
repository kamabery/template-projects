import { useState, type ReactNode } from 'react'
import { useBooleanFlagValue } from '@openfeature/react-sdk'
import { Button } from '@/components/ui/button'
import type { Widget } from '@/lib/api'

/**
 * The scaffold's sample feature flag (flags.json, docs/FLAGS.md): a Low stock only toggle on the widget list, there
 * only while `widgets.low-stock-filter` is on. Off, the list is every widget and there is no toggle, as if the feature
 * did not exist. Delete this with the flag once you have one of your own.
 */
export function useLowStockFilter(widgets: Array<Widget>): { shown: Array<Widget>; toggle: ReactNode } {
  const on = useBooleanFlagValue('widgets.low-stock-filter', false)
  const [pressed, setPressed] = useState(false)

  if (!on) {
    return { shown: widgets, toggle: null }
  }

  return {
    shown: pressed ? widgets.filter((widget) => widget.isLowStock) : widgets,
    toggle: (
      <Button variant={pressed ? 'primary' : 'ghost'} aria-pressed={pressed} onClick={() => setPressed(!pressed)}>
        Low stock only
      </Button>
    ),
  }
}
