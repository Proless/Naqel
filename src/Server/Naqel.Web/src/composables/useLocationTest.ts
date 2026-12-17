import { useToast } from '@nuxt/ui/composables'
import { ref } from 'vue'
import { NaqelError } from '../api/client'
import { t } from '../i18n'
import type { LocationTest } from '../lib/locations'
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

  async function run(name: string | null, test: () => Promise<LocationTest>): Promise<void> {
    running.value = true
    try {
      const result = await test()
      toast.add({
        color: 'success',
        icon: 'i-lucide-circle-check',
        title: name ? t('locations.testing.works', { name }) : t('locations.testing.worksNew'),
        description: result.written ? t('locations.testing.written') : t('locations.testing.read'),
      })
    } catch (failure) {
      toast.add({
        color: 'error',
        icon: 'i-lucide-circle-x',
        title: name ? t('locations.testing.failed', { name }) : t('locations.testing.failedNew'),
        description: failure instanceof NaqelError ? failure.message : String(failure),
      })
    } finally {
      running.value = false
    }
  }

  return {
    running,
    /** Tries the kept location named. */
    test: (name: string) => run(name, () => locations.test(name)),
    /** Tries what's typed; for a location being changed, its kept secrets where none is typed. */
    testSettings: (kind: string, settings: Record<string, string>, name: string | null) =>
      run(name, () => locations.testSettings(kind, settings, name)),
  }
}
