import { computed, ref, type Ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { joinParts } from '../i18n'
import { placeOf } from '../lib/destinations'
import type { LocationInfo } from '../lib/locations'
import { useDesktop } from '../stores/desktop'
import { useLocations } from '../stores/locations'

// What isn't a place itself, but gets one when it's chosen
const PICK = '__pick__'
const NEW = '__new__'

// The folders of the computer picked so far, which stay there to choose again
const folders = ref<{ label: string; value: string }[]>([])

/**
 * Where transfers can go, as the items of a choice: the locations, a new one made then and there, and in the desktop app the
 * folders of the computer picked through it. Whoever uses it shows a LocationDialog with `making` and `made`.
 */
export function useDestinationChoices() {
  const locations = useLocations()
  const desktop = useDesktop()
  const { t } = useI18n()

  const newLocation = computed(() => ({ label: t('transfers.adding.newLocation'), value: NEW, icon: 'i-lucide-folder-plus' }))
  const destinations = computed(() => [
    ...locations.all.filter((location) => location.available).map((location) => ({ label: joinParts(location.name, location.uri), value: location.uri })),
    ...folders.value,
    ...(desktop.available ? [{ label: t('transfers.adding.computerFolder'), value: PICK, icon: 'i-lucide-folder-search' }] : []),
    newLocation.value,
  ])

  const making = ref(false)
  let then: ((location: LocationInfo) => void) | null = null
  function make(use: (location: LocationInfo) => void): void {
    then = use
    making.value = true
  }

  async function pick(use: (uri: string) => void): Promise<void> {
    const folder = await desktop.pickFolder(t('transfers.adding.pickFolder')).catch(() => null)
    if (!folder) return
    if (!folders.value.some((each) => each.value === folder.uri)) folders.value = [...folders.value, { label: folder.path, value: folder.uri }]
    use(folder.uri)
  }

  return {
    destinations,
    /** The first place there is, to start from. */
    first: computed(() => destinations.value.find(({ value }) => value !== PICK && value !== NEW)?.value),
    /** The item that makes a location, for a choice of locations alone, and what makes it. */
    newLocation,
    isNewLocation: (value: string | undefined): boolean => value === NEW,
    make,
    /** Whether the dialog that makes a location is open. */
    making,
    /** Takes in the location the dialog made, which goes on as the choice. */
    made(location: LocationInfo): void {
      then?.(location)
      then = null
    },
    /**
     * A destination as what's chosen of the items: one in a location is chosen as the location, and its folder has a field of its
     * own (DestinationFolder).
     */
    choiceOf: (destination: Ref<string | undefined>) =>
      computed({
        get: () => placeOf(destination.value)?.location ?? destination.value,
        set(value: string | undefined) {
          const use = (uri: string) => (destination.value = uri)
          if (value === PICK) void pick(use)
          else if (value === NEW) make((location) => use(location.uri))
          else if (value !== undefined) use(value)
        },
      }),
  }
}
