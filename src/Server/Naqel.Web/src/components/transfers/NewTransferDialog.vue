<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { computed, reactive, ref, watch } from 'vue'
import type { NaqelErrorCode } from '../../api/client'
import { parseLinks } from '../../lib/actions'
import { destinationFor, uploadLink, type PickedItem } from '../../lib/files'
import { catalogQueryFor } from '../../lib/plugins'
import type { LocationInfo } from '../../lib/locations'
import { useDesktop } from '../../stores/desktop'
import { useTransfers } from '../../stores/transfers'
import { useLocations } from '../../stores/locations'
import { useServer } from '../../stores/server'
import AddLocationDialog from '../locations/AddLocationDialog.vue'
import LocationBrowser from '../locations/LocationBrowser.vue'
import FindPluginDialog from '../plugins/FindPluginDialog.vue'

// Starts transfers, one action for every way (9c): Links downloads links, pasted, typed or dropped, one per line, to a
// storage location, or in the desktop app to a folder of the computer; Files sends files and folders picked in a
// location, or of the computer in the desktop app, to a location, a folder of the computer, or a link to upload to.
// Whether that's an upload or a copy follows from where they go. What's missing is made here (9d): a location, from
// any choice of one, and a plugin, found in the catalog, for links nothing handles.
const open = defineModel<boolean>('open', { default: false })
const props = defineProps<{ links?: string }>()
const transfers = useTransfers()
const locations = useLocations()
const server = useServer()
const desktop = useDesktop()
const toast = useToast()

const tab = ref<'links' | 'files'>('links')
const tabs = [
  { label: 'Links', value: 'links', icon: 'i-lucide-link' },
  { label: 'Files', value: 'files', icon: 'i-lucide-files' },
]
const adding = ref(false)
const problem = ref<string | null>(null)

// Where they go: a location, a new one made here, a folder of the computer picked through the app, or, for files, a link
const PICK = '__pick__'
const LINK = '__link__'
const NEW = '__new__'
const newLocation = { label: 'New location…', value: NEW, icon: 'i-lucide-folder-plus' }
const folders = ref<{ label: string; value: string }[]>([])
const destinations = computed(() => [
  ...locations.all.filter((location) => location.available).map((location) => ({ label: `${location.name} · ${location.uri}`, value: location.uri })),
  ...folders.value,
  ...(desktop.available ? [{ label: 'A folder on this computer…', value: PICK, icon: 'i-lucide-folder-search' }] : []),
  newLocation,
])
const destination = ref<string | undefined>()
function choose(value: string | undefined, set: (value: string) => void): void {
  if (value === PICK) void pickFolder(set)
  else if (value === NEW) makeLocation((location) => set(location.uri))
  else if (value !== undefined) set(value)
}

// A location made from a choice of one goes on as the choice
const makingLocation = ref(false)
let madeLocation: ((location: LocationInfo) => void) | null = null
function makeLocation(then: (location: LocationInfo) => void): void {
  madeLocation = then
  makingLocation.value = true
}
function locationAdded(location: LocationInfo): void {
  madeLocation?.(location)
  madeLocation = null
}
async function pickFolder(set: (value: string) => void): Promise<void> {
  const folder = await desktop.pickFolder('Save to').catch(() => null)
  if (!folder) return
  if (!folders.value.some((each) => each.value === folder.uri)) folders.value = [...folders.value, { label: folder.path, value: folder.uri }]
  set(folder.uri)
}
const pickedDestination = computed({
  get: () => destination.value,
  set: (value: string | undefined) => choose(value, (chosen) => (destination.value = chosen)),
})

// Links
const text = ref('')
const problems = ref<{ link: string; error: string; code?: NaqelErrorCode }[]>([])
const parsed = computed(() => parseLinks(text.value))

// Files: picked from a location, or from the computer in the desktop app, kept across folders and sources
const COMPUTER = '__computer__'
const sources = computed(() => [
  ...(desktop.available ? [{ label: 'This computer', value: COMPUTER, icon: 'i-lucide-monitor' }] : []),
  ...locations.all.filter((location) => location.available).map((location) => ({ label: location.name, value: location.name, icon: 'i-lucide-folder' })),
  newLocation,
])
const source = ref<string | undefined>()
const pickedSource = computed({
  get: () => source.value,
  set: (value: string | undefined) => (value === NEW ? makeLocation((location) => (source.value = location.name)) : (source.value = value)),
})
const picked = reactive(new Map<string, PickedItem>())
const pickedUris = computed(() => new Set(picked.keys()))
const pickedItems = computed(() => [...picked.values()])
const fromComputer = computed(() => source.value === COMPUTER)
const leaveOut = (uri: string) => picked.delete(uri)
function toggle(item: PickedItem, on: boolean): void {
  if (on) picked.set(item.uri, item)
  else picked.delete(item.uri)
}
async function pickFiles(): Promise<void> {
  const files = await desktop.pickFiles('Choose files').catch(() => [])
  files.forEach((file) => picked.set(file.uri, { name: file.name, uri: file.uri, isFolder: false }))
}
const to = ref<string | undefined>()
const pickedTo = computed({
  get: () => to.value,
  set: (value: string | undefined) => (value === LINK ? (to.value = LINK) : choose(value, (chosen) => (to.value = chosen))),
})
const targets = computed(() => [...destinations.value, { label: 'A link to upload to…', value: LINK, icon: 'i-lucide-link' }])
const link = ref('')
const toLink = computed(() => to.value === LINK)
// What was wrong goes once something it was about changes
watch([tab, source, to, link, text, destination], () => (problem.value = null))
const fileProblems = ref<{ name: string; error: string; code?: NaqelErrorCode }[]>([])

// A plugin for what nothing handles: the first link that couldn't be added for it, or the link files were to upload to
const finding = ref(false)
const unhandled = computed(() => {
  if (tab.value === 'links') {
    const link = problems.value.find((failed) => failed.code === 'UnsupportedLink')?.link
    const query = link ? catalogQueryFor(link) : null
    return query ? { query, reason: `Nothing handles ${query} links yet. Install a plugin that does, then add them again.` } : null
  }
  const query = toLink.value && fileProblems.value.some((failed) => failed.code === 'UnsupportedLink') ? catalogQueryFor(link.value) : null
  return query ? { query, reason: `Nothing uploads to ${query} links yet. Install a plugin that does, then add them again.` } : null
})

// Also when it's open from the start, as when links handed over open the transfers with it
watch([open, () => props.links], async ([isOpen, links], [wasOpen] = [false, undefined]) => {
  if (!isOpen) return
  // Links handed over while it's open join those there
  if (wasOpen) {
    if (links) {
      text.value = [text.value.trim(), links].filter(Boolean).join('\n')
      tab.value = 'links'
    }
    return
  }
  tab.value = 'links'
  text.value = links ?? ''
  problems.value = []
  fileProblems.value = []
  problem.value = null
  picked.clear()
  link.value = ''
  await locations.load().catch(() => undefined)
  destination.value = server.defaultDestination ?? destinations.value.find((choice) => choice.value !== PICK && choice.value !== NEW)?.value
  source.value = sources.value.find((choice) => choice.value !== NEW)?.value
  to.value = undefined
}, { immediate: true })

function onDrop(event: DragEvent): void {
  const dropped = event.dataTransfer?.getData('text/uri-list') || event.dataTransfer?.getData('text/plain') || ''
  if (dropped) {
    text.value = [text.value.trim(), dropped.trim()].filter(Boolean).join('\n')
  }
}

const count = computed(() => (tab.value === 'links' ? parsed.value.links.length : picked.size))
const action = computed(() => {
  if (tab.value === 'links') return count.value > 1 ? `Add ${count.value} downloads` : 'Add download'
  return count.value > 1 ? `Add ${count.value} transfers` : 'Add transfer'
})

async function add(): Promise<void> {
  problem.value = null
  if (tab.value === 'links') await addLinks()
  else await addFiles()
}

async function addLinks(): Promise<void> {
  if (parsed.value.links.length === 0) {
    problem.value = parsed.value.invalid.length > 0 ? `"${parsed.value.invalid[0]}" isn't a link.` : 'Paste or type at least one link.'
    return
  }
  if (!destination.value) {
    problem.value = desktop.available ? 'Choose where they go.' : 'Choose where they go. The server saves only to its storage locations.'
    return
  }
  adding.value = true
  try {
    const results = await transfers.add(parsed.value.links, destination.value)
    const added = results.filter((result) => !result.error).length
    problems.value = results.flatMap((result) => (result.error ? [{ link: result.link, error: result.error, code: result.code }] : []))
    if (added > 0) {
      toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: added === 1 ? 'Added a download' : `Added ${added} downloads` })
    }
    if (problems.value.length === 0) {
      open.value = false
    } else {
      // What couldn't be added stays, to change or try again
      text.value = problems.value.map((failed) => failed.link).join('\n')
    }
  } finally {
    adding.value = false
  }
}

async function addFiles(): Promise<void> {
  if (picked.size === 0) {
    problem.value = 'Pick at least one file or folder.'
    return
  }
  let target = to.value
  if (target === LINK) {
    const typed = uploadLink(link.value)
    if ('error' in typed) {
      problem.value = typed.error
      return
    }
    target = typed.link
  }
  if (!target) {
    problem.value = 'Choose where they go.'
    return
  }
  const items = [...picked.values()]
  adding.value = true
  try {
    const results = await transfers.addEach(items.map((item) => ({ reference: item.uri, destination: destinationFor(item, target) })))
    const added = results.filter((result) => !result.error).length
    fileProblems.value = results.flatMap((result, i) => (result.error ? [{ name: items[i]!.name, error: result.error, code: result.code }] : []))
    if (added > 0) {
      toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: added === 1 ? 'Added a transfer' : `Added ${added} transfers` })
    }
    // What couldn't be added stays picked, to change or try again
    items.forEach((item, i) => !results[i]!.error && picked.delete(item.uri))
    if (fileProblems.value.length === 0) open.value = false
  } finally {
    adding.value = false
  }
}
</script>

<template>
  <UModal v-model:open="open" title="New transfer" :description="tab === 'links' ? 'Paste or drop links, one per line.' : 'Pick files and folders, and where they go.'" :ui="{ content: 'sm:max-w-xl' }">
    <template #body>
      <UTabs v-model="tab" :items="tabs" :content="false" class="mb-4" aria-label="What to transfer" />
      <form id="new-transfer" class="form" novalidate @submit.prevent="add">
        <template v-if="tab === 'links'">
          <UFormField label="Links" :help="`${parsed.links.length} ${parsed.links.length === 1 ? 'link' : 'links'}`">
            <UTextarea
              v-model="text"
              :rows="4"
              autoresize
              :maxrows="10"
              placeholder="https://example.com/file.iso"
              class="w-full"
              :ui="{ base: 'font-(family-name:--font-numeric) text-xs' }"
              autofocus
              @drop.prevent="onDrop"
              @dragover.prevent
            />
          </UFormField>
          <UFormField label="Save to">
            <USelect v-model="pickedDestination" :items="destinations" :placeholder="desktop.available ? 'Choose a folder or a location' : 'Choose a storage location'" class="w-full" />
          </UFormField>
          <ul v-if="problems.length" class="form__problems" role="alert">
            <li v-for="failed in problems" :key="failed.link"><span class="numeric">{{ failed.link }}</span>: {{ failed.error }}</li>
          </ul>
        </template>
        <template v-else>
          <UFormField label="From">
            <USelect v-model="pickedSource" :items="sources" placeholder="Choose where they are" class="w-full" />
          </UFormField>
          <UButton v-if="fromComputer" color="neutral" variant="outline" icon="i-lucide-folder-open" class="self-start" @click="pickFiles">Choose files…</UButton>
          <LocationBrowser v-else-if="source" :location="source" :picked="pickedUris" @toggle="toggle" />
          <div v-if="pickedItems.length > 0" class="form__picked" aria-label="Picked">
            <UBadge v-for="item in pickedItems" :key="item.uri" color="neutral" variant="soft" class="form__chip">
              <UIcon :name="item.isFolder ? 'i-lucide-folder' : 'i-lucide-file'" aria-hidden="true" />
              {{ item.name }}
              <UButton icon="i-lucide-x" color="neutral" variant="link" size="xs" class="p-0" :aria-label="`Leave out ${item.name}`" @click="leaveOut(item.uri)" />
            </UBadge>
          </div>
          <UFormField label="To">
            <USelect v-model="pickedTo" :items="targets" placeholder="Choose a location, or a link to upload to" class="w-full" />
          </UFormField>
          <UFormField v-if="toLink" label="Link" help="A folder on a server something uploads to, such as WebDAV.">
            <UInput v-model="link" placeholder="https://dav.example.com/files/" class="w-full" :ui="{ base: 'font-(family-name:--font-numeric) text-xs' }" />
          </UFormField>
          <ul v-if="fileProblems.length" class="form__problems" role="alert">
            <li v-for="failed in fileProblems" :key="failed.name"><span class="numeric">{{ failed.name }}</span>: {{ failed.error }}</li>
          </ul>
        </template>
        <UButton v-if="unhandled" color="neutral" variant="outline" icon="i-lucide-puzzle" class="self-start" @click="finding = true">Find a plugin for {{ unhandled.query }} links</UButton>
        <p v-if="problem" class="form__error" role="alert">{{ problem }}</p>
      </form>
      <AddLocationDialog v-model:open="makingLocation" @added="locationAdded" />
      <FindPluginDialog v-if="unhandled" v-model:open="finding" :query="unhandled.query" :reason="unhandled.reason" />
    </template>
    <template #footer>
      <div class="form__actions">
        <UButton color="neutral" variant="outline" @click="open = false">Cancel</UButton>
        <UButton type="submit" form="new-transfer" icon="i-lucide-plus" :loading="adding">{{ action }}</UButton>
      </div>
    </template>
  </UModal>
</template>

<style scoped>
.form {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.form__error,
.form__problems {
  color: var(--color-danger);
}
.form__problems {
  margin: 0;
  padding-left: var(--space-4);
  font-size: var(--text-xs);
  overflow-wrap: anywhere;
}
.form__picked {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
}
.form__chip {
  gap: var(--space-1);
  overflow-wrap: anywhere;
}
.form__actions {
  display: flex;
  justify-content: flex-end;
  gap: var(--space-2);
  width: 100%;
}
</style>
