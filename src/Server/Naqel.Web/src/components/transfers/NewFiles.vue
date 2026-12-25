<script setup lang="ts">
import { computed, reactive, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useDestinationChoices } from '../../composables/useDestinationChoices'
import { destinationFor, uploadLink, type PickedItem } from '../../lib/files'
import type { Added } from '../../lib/jobs'
import type { ExposedTab, NotAdded, ToAdd } from '../../lib/new-transfers'
import { catalogQueryFor } from '../../lib/plugins'
import { useDesktop } from '../../stores/desktop'
import { useLocations } from '../../stores/locations'
import DestinationFolder from '../locations/DestinationFolder.vue'
import LocationBrowser from '../locations/LocationBrowser.vue'
import LocationDialog from '../locations/LocationDialog.vue'
import NewNotAdded from './NewNotAdded.vue'
import NewPanes from './NewPanes.vue'

// The files and folders of New to send, picked in a location, or of the computer in the desktop app, and kept across folders
// and sources; and where to: a location, a folder of the computer, or a link to upload to, which makes it an upload rather than
// a copy. What's the same for links is in its slot
const problem = defineModel<string | null>('problem', { required: true })
const locations = useLocations()
const desktop = useDesktop()
const { t } = useI18n()
const { destinations, newLocation, isNewLocation, choiceOf, make, making, made } = useDestinationChoices()

const COMPUTER = '__computer__'
const sources = computed(() => [
  ...(desktop.available ? [{ label: t('transfers.adding.thisComputer'), value: COMPUTER, icon: 'i-lucide-monitor' }] : []),
  ...locations.all.filter((location) => location.available).map((location) => ({ label: location.name, value: location.name, icon: 'i-lucide-folder' })),
  newLocation.value,
])
// The first there is, until another is chosen
const chosen = ref<string | undefined>()
const source = computed({
  get: () => chosen.value ?? sources.value.find(({ value }) => !isNewLocation(value))?.value,
  set: (value: string | undefined) => (isNewLocation(value) ? make((location) => (chosen.value = location.name)) : (chosen.value = value)),
})
const picked = reactive(new Map<string, PickedItem>())
const uris = computed(() => new Set(picked.keys()))
const items = computed(() => [...picked.values()])
function toggle(item: PickedItem, on: boolean): void {
  if (on) picked.set(item.uri, item)
  else picked.delete(item.uri)
}
async function pickFiles(): Promise<void> {
  const files = await desktop.pickFiles(t('transfers.adding.pickFiles')).catch(() => [])
  files.forEach((file) => picked.set(file.uri, { name: file.name, uri: file.uri, isFolder: false }))
}

const LINK = '__link__'
const to = ref<string | undefined>()
const pickedTo = choiceOf(to)
const targets = computed(() => [...destinations.value, { label: t('transfers.adding.uploadLink'), value: LINK, icon: 'i-lucide-link' }])
const link = ref('')
const toLink = computed(() => to.value === LINK)

// What was wrong goes once something it was about changes
watch([source, to, link], () => (problem.value = null))

const count = computed(() => picked.size)
const failed = ref<NotAdded[]>([])
// A plugin for the link they were to upload to, where nothing does
const search = computed(() => (toLink.value && failed.value.some(({ code }) => code === 'UnsupportedLink') ? catalogQueryFor(link.value) : null))

function toAdd(): ToAdd {
  if (picked.size === 0) return { problem: t('transfers.adding.pickSome') }
  const typed = toLink.value ? uploadLink(link.value) : undefined
  if (typed && 'error' in typed) return { problem: typed.error }
  const target = typed ? typed.link : to.value
  if (!target) return { problem: t('transfers.adding.chooseWhere') }
  return { transfers: items.value.map((item) => ({ reference: item.uri, destination: destinationFor(item, target) })) }
}

function settle(results: readonly Added[]): void {
  const sent = items.value
  failed.value = results.flatMap(({ error, code }, i) => (error ? [{ what: sent[i]!.name, error, code }] : []))
  sent.forEach((item, i) => !results[i]!.error && picked.delete(item.uri))
}

defineExpose<ExposedTab>({ count, toAdd, settle })
</script>

<template>
  <div class="files">
    <NewPanes>
      <template #what>
        <UFormField :label="t('transfers.adding.from')">
          <USelect v-model="source" :items="sources" :placeholder="t('transfers.adding.chooseFrom')" class="w-full" />
        </UFormField>
        <AppButton v-if="source === COMPUTER" kind="secondary" icon="i-lucide-folder-open" class="self-start" @click="pickFiles">{{ t('transfers.adding.chooseFiles') }}</AppButton>
        <LocationBrowser v-else-if="source" :location="source" :picked="uris" @toggle="toggle" />
      </template>
      <template #how>
        <UFormField :label="t('transfers.adding.to')">
          <USelect v-model="pickedTo" :items="targets" :placeholder="t('transfers.adding.chooseTo')" class="w-full" />
        </UFormField>
        <DestinationFolder v-model="to" />
        <UFormField v-if="toLink" :label="t('transfers.adding.link')" :help="t('transfers.adding.linkHelp')">
          <UInput v-model="link" dir="auto" placeholder="https://dav.example.com/files/" class="w-full" :ui="{ base: 'font-(family-name:--font-numeric) text-xs' }" />
        </UFormField>
        <slot />
        <div v-if="items.length > 0" class="files__picked" :aria-label="t('transfers.adding.picked')">
          <UBadge v-for="item in items" :key="item.uri" color="neutral" variant="soft" class="files__chip">
            <UIcon :name="item.isFolder ? 'i-lucide-folder' : 'i-lucide-file'" aria-hidden="true" />
            {{ item.name }}
            <AppButton kind="link" icon="i-lucide-x" size="xs" class="p-0" :aria-label="t('transfers.adding.leaveOut', { name: item.name })" @click="picked.delete(item.uri)" />
          </UBadge>
        </div>
      </template>
    </NewPanes>
    <NewNotAdded :failed="failed" :search="search" :reason="t('transfers.adding.unhandledUpload', { scheme: search ?? '' })" />
    <LocationDialog v-model:open="making" @added="made" />
  </div>
</template>

<style scoped>
.files {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.files__picked {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
}
.files__chip {
  gap: var(--space-1);
  overflow-wrap: anywhere;
}
</style>
