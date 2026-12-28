<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { cleanFolder, recentFolders } from '../../lib/destinations'
import { iconOf, locationTitle } from '../../lib/locations'
import { useLocations } from '../../stores/locations'
import { useTransfers } from '../../stores/transfers'
import LocationBrowser from './LocationBrowser.vue'

// Finds a folder of a location to save to: one of those transfers saved to before, one opened below, or a new one, which
// is only named here and made when something is saved in it, as every kind of storage does. A name typed and not added
// yet is meant too. With `among`, it can be in another of the locations.
const open = defineModel<boolean>('open', { default: false })
const props = defineProps<{
  location: string
  folder: string
  among?: boolean
  title?: string
  /** What the button that takes the folder says. */
  action?: string
  /** Why a folder can't be chosen, or null for one that can. */
  refuse?: (folder: string, location: string) => string | null
  /** What there is to know before a folder of a location is chosen. */
  note?: (location: string) => string | null
}>()
const emit = defineEmits<{ choose: [folder: string, location: string] }>()
const locations = useLocations()
const transfers = useTransfers()
const { t } = useI18n()

const place = ref(props.location)
const path = ref('')
const name = ref('')
watch(open, (isOpen) => {
  if (!isOpen) return
  place.value = props.location
  path.value = props.folder
  name.value = ''
}, { immediate: true })

const places = computed(() => locations.all.filter((location) => location.available).map((location) => ({ label: location.title, value: location.name, icon: iconOf(location) })))
const refused = (folder: string) => props.refuse?.(folder, place.value) ?? null
const recent = computed(() => (open.value ? recentFolders(transfers.all, place.value).filter((folder) => refused(folder) === null) : []))
const added = computed(() => cleanFolder(name.value))
const withAdded = () => [path.value, added.value].filter(Boolean).join('/')
function add(): void {
  if (!added.value) return
  path.value = withAdded()
  name.value = ''
}
function choose(folder: string): void {
  emit('choose', folder, place.value)
  open.value = false
}
</script>

<template>
  <AppDialog v-model:open="open" :title="title ?? t('locations.folder.title', { location: locationTitle(location) })">
    <template #body>
      <div class="finder" data-testid="folder-dialog">
        <UFormField v-if="among" :label="t('transfers.filter.location')">
          <USelect v-model="place" :items="places" :icon="places.find(({ value }) => value === place)?.icon" class="w-full" data-testid="folder-location" />
        </UFormField>
        <div v-if="recent.length > 0" class="finder__recent" role="group" :aria-label="t('locations.folder.recent')">
          <span class="finder__label">{{ t('locations.folder.recent') }}</span>
          <AppButton v-for="folder in recent" :key="folder" kind="secondary" size="xs" icon="i-lucide-history" @click="choose(folder)"><bdi>{{ folder }}</bdi></AppButton>
        </div>
        <LocationBrowser v-model:path="path" :location="place" folders-only />
        <form novalidate @submit.prevent.stop="add">
          <UFormField :label="t('locations.folder.new')">
            <div class="finder__new">
              <UInput v-model="name" dir="auto" autocomplete="off" :placeholder="t('locations.folder.newPlaceholder')" class="finder__name" />
              <AppButton type="submit" kind="secondary" icon="i-lucide-folder-plus" :disabled="!added">{{ t('locations.folder.add') }}</AppButton>
            </div>
          </UFormField>
        </form>
        <p v-if="note?.(place)" class="finder__note">{{ note(place) }}</p>
      </div>
    </template>
    <template #footer>
      <div class="finder__actions">
        <span class="finder__refused" role="status">{{ refused(withAdded()) }}</span>
        <AppButton kind="secondary" @click="open = false">{{ t('common.cancel') }}</AppButton>
        <AppButton icon="i-lucide-folder-check" :disabled="refused(withAdded()) !== null" @click="choose(withAdded())">{{ action ?? t('locations.folder.use') }}</AppButton>
      </div>
    </template>
  </AppDialog>
</template>

<style scoped>
.finder {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.finder__recent {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
}
.finder__label {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.finder__new {
  display: flex;
  gap: var(--space-2);
}
.finder__name {
  flex: 1;
  min-width: 0;
}
.finder__note,
.finder__refused {
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.finder__refused {
  flex: 1;
  overflow-wrap: anywhere;
}
/* Beside the buttons there's no room for more than a word a line */
@media (max-width: 639px) {
  .finder__refused:not(:empty) {
    flex-basis: 100%;
  }
}
.finder__actions {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: flex-end;
  gap: var(--space-2);
  width: 100%;
}
</style>
