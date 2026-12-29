import { useToast } from '@nuxt/ui/composables'
import { ref } from 'vue'
import { t } from '../i18n'
import type { LocationTest } from '../lib/locations'
import { messageOf } from '../lib/errors'
import { useLocations } from '../stores/locations'

/**
 * Tries a location, kept or as it's typed, and says how it went in a toast: that it works, and whether a file was
 * written there, or why it doesn't. Locations' rows and the location's dialog both try them.
 */
export function useLocationTest() {
  const locations = useLocations()
  const toast = useToast()
  /** Whether a test is running */
  const running = ref(false)

  async function run(test: () => Promise<LocationTest>, handled: (failure: unknown) => boolean = () => false): Promise<void> {
    running.value = true
    try {
      const result = await test()
      toast.add({
        color: 'success',
        icon: 'i-lucide-circle-check',
        title: t('locations.testing.works'),
        description: result.written ? t('locations.testing.written') : t('locations.testing.read'),
      })
    } catch (failure) {
      if (handled(failure)) return
      toast.add({
        color: 'error',
        icon: 'i-lucide-circle-x',
        title: t('locations.testing.failed'),
        description: messageOf(failure),
      })
    } finally {
      running.value = false
    }
  }

  return {
    running,
    /** Tries the kept location named. */
    test: (name: string) => run(() => locations.test(name)),
    /** Tries what's typed; for a location being changed, its kept secrets where none is typed. No toast for a failure that's `handled`. */
    testSettings: (kind: string, settings: Record<string, string>, name: string | null, handled?: (failure: unknown) => boolean) =>
      run(() => locations.testSettings(kind, settings, name), handled),
  }
}
