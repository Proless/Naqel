<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { until, useMediaQuery } from '@vueuse/core'
import { computed, onScopeDispose, reactive, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { joinParts } from '../../i18n'
import { translatePlugin } from '../../i18n/plugins'
import type { NaqelErrorCode } from '../../api/client'
import { parseLinks } from '../../lib/actions'
import { writeModes, type NewTransfer, type WriteMode } from '../../lib/jobs'
import { placeOf } from '../../lib/destinations'
import { destinationFor, uploadLink, type PickedItem } from '../../lib/files'
import { catalogQueryFor } from '../../lib/plugins'
import type { LocationInfo } from '../../lib/locations'
import { useLinkInspections } from '../../composables/useLinkInspections'
import { useLinkResolvers } from '../../composables/useLinkResolvers'
import { useSignIn } from '../../composables/useSignIn'
import { useDesktop } from '../../stores/desktop'
import { useResolvers } from '../../stores/resolvers'
import { useTransfers, type Added } from '../../stores/transfers'
import { useLocations } from '../../stores/locations'
import { useServer } from '../../stores/server'
import { useSettings } from '../../stores/settings'
import LocationDialog from '../locations/LocationDialog.vue'
import DestinationFolder from '../locations/DestinationFolder.vue'
import LocationBrowser from '../locations/LocationBrowser.vue'
import PluginCatalogDialog from '../plugins/PluginCatalogDialog.vue'
import LinkCard from './LinkCard.vue'

// Starts transfers, one action for every way (9c): Links downloads links, pasted, typed or dropped, one per line, to a
// storage location, or in the desktop app to a folder of the computer; Files sends files and folders picked in a
// location, or of the computer in the desktop app, to a location, a folder of the computer, or a link to upload to.
// Whether that's an upload or a copy follows from where they go. What's missing is made here (9d): a location, from
// any choice of one, and a plugin, found in the catalog, for links nothing handles. What to transfer is beside where it
// goes, a location and a folder in it, and how, and below them a card for each link its resolver has something to say about.
const open = defineModel<boolean>('open', { default: false })
const props = defineProps<{ links?: string }>()
const transfers = useTransfers()
const locations = useLocations()
const server = useServer()
const settings = useSettings()
const desktop = useDesktop()
const resolvers = useResolvers()
const toast = useToast()
const { t } = useI18n()

const tab = ref<'links' | 'files'>('links')
const tabs = computed(() => [
  { label: t('transfers.adding.links'), value: 'links', icon: 'i-lucide-link' },
  { label: t('transfers.adding.files'), value: 'files', icon: 'i-lucide-files' },
])
const problem = ref<string | null>(null)
// What these transfers do with a file that's there: the setting's, unless chosen otherwise here
const writeMode = ref<WriteMode>('KeepBoth')
const writeModeHelp = computed(() => writeModes.find((mode) => mode.value === writeMode.value)?.description)

// The labels these get, which rules can go by; those transfers have already are there to choose
const labels = ref<string[]>([])
const knownLabels = computed(() => [...new Set([...(settings.current?.rules ?? []).flatMap((rule) => rule.labels), ...transfers.all.flatMap((job) => job.labels)])].filter((label) => !labels.value.includes(label)).slice(0, 6))

// Which resolver gets the links, a segment for each that takes one of them: Automatic, each link to the first that takes it,
// or one chosen for all; one that takes any link, such as yt-dlp, takes pages of sites it doesn't list, and another refuses
// what it doesn't take, saying why. The field is there before the links are, so nothing moves as they're typed
const AUTOMATIC = '__automatic__'
const resolver = ref(AUTOMATIC)
const hasResolvers = computed(() => resolvers.all.length > 1)
// Where they go: where the rules say, once there are some, unless one is chosen; a location, a new one made here, a folder of the computer picked through the app, or, for files, a link
const RULES = '__rules__'
const PICK = '__pick__'
const LINK = '__link__'
const NEW = '__new__'
const newLocation = computed(() => ({ label: t('transfers.adding.newLocation'), value: NEW, icon: 'i-lucide-folder-plus' }))
const folders = ref<{ label: string; value: string }[]>([])
const destinations = computed(() => [
  ...locations.all.filter((location) => location.available).map((location) => ({ label: joinParts(location.name, location.uri), value: location.uri })),
  ...folders.value,
  ...(desktop.available ? [{ label: t('transfers.adding.computerFolder'), value: PICK, icon: 'i-lucide-folder-search' }] : []),
  newLocation.value,
])
const hasRules = computed(() => settings.current?.rules.some((rule) => rule.enabled) ?? false)
const linkDestinations = computed(() => [...(hasRules.value ? [{ label: t('transfers.adding.byRules'), value: RULES, icon: 'i-lucide-route' }] : []), ...destinations.value])
const destination = ref<string | undefined>()
const byRules = computed(() => destination.value === RULES)
const destinationHint = computed(() => (desktop.available ? t('transfers.adding.chooseFolderOrLocation') : t('transfers.adding.chooseLocation')))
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
  const folder = await desktop.pickFolder(t('transfers.adding.pickFolder')).catch(() => null)
  if (!folder) return
  if (!folders.value.some((each) => each.value === folder.uri)) folders.value = [...folders.value, { label: folder.path, value: folder.uri }]
  set(folder.uri)
}
// A destination in a location is chosen as the location, and its folder in a field of its own
const choiceOf = (value: string | undefined) => placeOf(value)?.location ?? value
const pickedDestination = computed({
  get: () => choiceOf(destination.value),
  set: (value: string | undefined) => choose(value, (chosen) => (destination.value = chosen)),
})

// Links, in a field as tall as what's beside it, or short where that's below it
const wide = useMediaQuery('(min-width: 640px)')
const text = ref('')
const problems = ref<{ link: string; error: string; code?: NaqelErrorCode }[]>([])
const parsed = computed(() => parseLinks(text.value))
const typedLinks = computed(() => parsed.value.links)
const typing = computed(() => open.value && tab.value === 'links')
const { choices, known, takersOf, automaticOf } = useLinkResolvers(typedLinks, typing)
const chosenResolver = computed(() => (resolver.value === AUTOMATIC ? undefined : resolver.value))
const resolverChoices = computed(() => [{ label: t('transfers.adding.automatic'), value: AUTOMATIC }, ...choices.value.map((name) => ({ label: resolvers.titleOf(name), value: name }))])
const resolverHelp = computed(() =>
  !chosenResolver.value
    ? t('transfers.adding.automaticHelp')
    : resolvers.all.find((each) => each.name === chosenResolver.value)?.anyLink
      ? t('transfers.adding.resolverHelp')
      : t('transfers.adding.resolverOwnLinks'),
)
// One that takes none of the links any more isn't kept
watch([choices, known], () => {
  if (chosenResolver.value && known.value && !choices.value.includes(chosenResolver.value)) resolver.value = AUTOMATIC
})
// Each link's resolver looks at it as it's typed, and asks for its transfer with a form of its own, such as a video's
// qualities; one it has nothing to say about, such as a file's, shows nothing
const { shown: cards, look, offerOf, ask, transfersOf, unchosen } = useLinkInspections(typedLinks, chosenResolver, typing, takersOf)

// A torrent file of this device, which a server can't read by itself, is kept with it, and goes on as a link
const filePicker = ref<HTMLInputElement | null>(null)
const keeping = ref(false)
async function keepFiles(files: Iterable<File>): Promise<void> {
  keeping.value = true
  problem.value = null
  try {
    for (const file of files) {
      const link = await transfers.keepFile(file)
      text.value = [text.value.trim(), link].filter(Boolean).join('\n')
    }
  } catch (failure) {
    problem.value = failure instanceof Error ? failure.message : String(failure)
  } finally {
    keeping.value = false
  }
}
async function filesPicked(event: Event): Promise<void> {
  const picker = event.target as HTMLInputElement
  await keepFiles([...(picker.files ?? [])])
  // The same file can be picked again
  picker.value = ''
}

// One that needs an account is signed in to from its card; every card that waited for that account is looked at again
const { signingIn, signIn } = useSignIn()
async function signInFor(link: string, service: string): Promise<void> {
  if (await signIn(service, link)) cards.value.filter((card) => card.signInTo === service).forEach((card) => look(card.link))
}

// Files: picked from a location, or from the computer in the desktop app, kept across folders and sources
const COMPUTER = '__computer__'
const sources = computed(() => [
  ...(desktop.available ? [{ label: t('transfers.adding.thisComputer'), value: COMPUTER, icon: 'i-lucide-monitor' }] : []),
  ...locations.all.filter((location) => location.available).map((location) => ({ label: location.name, value: location.name, icon: 'i-lucide-folder' })),
  newLocation.value,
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
  const files = await desktop.pickFiles(t('transfers.adding.pickFiles')).catch(() => [])
  files.forEach((file) => picked.set(file.uri, { name: file.name, uri: file.uri, isFolder: false }))
}
const to = ref<string | undefined>()
const pickedTo = computed({
  get: () => choiceOf(to.value),
  set: (value: string | undefined) => (value === LINK ? (to.value = LINK) : choose(value, (chosen) => (to.value = chosen))),
})
const targets = computed(() => [...destinations.value, { label: t('transfers.adding.uploadLink'), value: LINK, icon: 'i-lucide-link' }])
const link = ref('')
const toLink = computed(() => to.value === LINK)
// What was wrong goes once something it was about changes
watch([tab, source, to, link, text, destination, resolver], () => (problem.value = null))
const fileProblems = ref<{ name: string; error: string; code?: NaqelErrorCode }[]>([])

// A plugin for what nothing handles: the first link that couldn't be added for it, or the link files were to upload to
const finding = ref(false)
const unhandled = computed(() => {
  if (tab.value === 'links') {
    const link = problems.value.find((failed) => failed.code === 'UnsupportedLink')?.link
    const query = link ? catalogQueryFor(link) : null
    return query ? { query, reason: t('transfers.adding.unhandledLinks', { scheme: query }) } : null
  }
  const query = toLink.value && fileProblems.value.some((failed) => failed.code === 'UnsupportedLink') ? catalogQueryFor(link.value) : null
  return query ? { query, reason: t('transfers.adding.unhandledUpload', { scheme: query }) } : null
})

// Where New starts from, as far as that's known: the settings' ways, and the first locations there are
const starts = () => ({
  writeMode: settings.current?.writeMode ?? ('KeepBoth' as WriteMode),
  destination: hasRules.value ? RULES : (server.defaultDestination ?? destinations.value.find((choice) => choice.value !== PICK && choice.value !== NEW)?.value),
  source: sources.value.find((choice) => choice.value !== NEW)?.value,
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
  labels.value = []
  resolver.value = AUTOMATIC
  to.value = undefined
  const before = starts()
  writeMode.value = before.writeMode
  destination.value = before.destination
  source.value = before.source
  // Opened with the page, as by links handed over, it's there before the settings are, which say where things go; what was
  // chosen meanwhile stays
  await Promise.all([locations.load().catch(() => undefined), until(() => settings.current).toBeTruthy({ timeout: 5000 })])
  const now = starts()
  if (writeMode.value === before.writeMode) writeMode.value = now.writeMode
  if (destination.value === before.destination) destination.value = now.destination
  if (source.value === before.source) source.value = now.source
}, { immediate: true })

function onDrop(event: DragEvent): void {
  if (event.dataTransfer?.files.length) {
    void keepFiles([...event.dataTransfer.files])
    return
  }
  const dropped = event.dataTransfer?.getData('text/uri-list') || event.dataTransfer?.getData('text/plain') || ''
  if (dropped) {
    text.value = [text.value.trim(), dropped.trim()].filter(Boolean).join('\n')
  }
}

// A link is one transfer, or one for each of what it holds
const downloads = computed(() => parsed.value.links.map((link) => ({ link, transfers: transfersOf(link) })))
const count = computed(() => (tab.value === 'links' ? downloads.value.reduce((sum, { transfers }) => sum + transfers.length, 0) : picked.size))
const action = computed(() => {
  // Nothing chosen yet still says what it will add, as one
  const adds = Math.max(1, count.value)
  return tab.value === 'links' ? t('transfers.adding.addDownloads', { count: adds }) : t('transfers.adding.addTransfers', { count: adds })
})

// The transfers are added in one step, however many they are, and closing New before it, in any way, adds none of them; one
// opened again starts anew, whatever became of those
const adding = ref(false)
let sending: AbortController | null = null
function stop(): void {
  sending?.abort()
  sending = null
  adding.value = false
}
watch(open, (isOpen) => !isOpen && stop())
onScopeDispose(stop)

// What became of each, or nothing where that isn't known: New was closed, or the server didn't take them, which it then says
async function send(items: NewTransfer[], getBy?: string): Promise<Added[] | null> {
  const stopped = (sending = new AbortController()).signal
  adding.value = true
  try {
    return await transfers.addAll(items, { writeMode: writeMode.value, resolver: getBy, labels: labels.value }, stopped)
  } catch (failure) {
    if (!stopped.aborted) problem.value = failure instanceof Error ? failure.message : String(failure)
    return null
  } finally {
    if (!stopped.aborted) adding.value = false
  }
}

async function add(): Promise<void> {
  if (adding.value) return
  problem.value = null
  if (tab.value === 'links') await addLinks()
  else await addFiles()
}

async function addLinks(): Promise<void> {
  if (parsed.value.links.length === 0) {
    problem.value = parsed.value.invalid.length > 0 ? t('transfers.adding.notALink', { text: parsed.value.invalid[0] }) : t('transfers.adding.noLinks')
    return
  }
  if (!destination.value) {
    problem.value = desktop.available ? t('transfers.adding.chooseWhere') : t('transfers.adding.chooseWhereServer')
    return
  }
  // A torrent of which no file is chosen, or a playlist of which no video is, has nothing to download
  const none = unchosen()
  if (none) {
    problem.value = t('transfers.adding.chooseSome', { what: translatePlugin(none.pluginId, `jobSettings.${none.block.key}.title`, none.block.title), link: none.link })
    return
  }
  const target = byRules.value ? undefined : destination.value
  const links = downloads.value
  const results = await send(
    links.flatMap(({ transfers }) => transfers.map((transfer) => ({ ...transfer, destination: target }))),
    chosenResolver.value,
  )
  if (!results) return
  const added = results.filter(({ error }) => !error).length
  let next = 0
  problems.value = links.flatMap(({ link, transfers }) => {
    const failed = transfers.flatMap(({ reference }) => {
      const { error, code } = results[next++]!
      return error ? [{ link: reference, error, code }] : []
    })
    // Of a list none of whose transfers was added, the list itself stays
    return failed.length > 0 && failed.length === transfers.length ? [{ ...failed[0]!, link }] : failed
  })
  if (added > 0) {
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('transfers.adding.addedDownloads', { count: added }) })
  }
  if (problems.value.length === 0) {
    open.value = false
  } else {
    // What couldn't be added stays, to change or try again
    text.value = problems.value.map((failed) => failed.link).join('\n')
  }
}

async function addFiles(): Promise<void> {
  if (picked.size === 0) {
    problem.value = t('transfers.adding.pickSome')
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
    problem.value = t('transfers.adding.chooseWhere')
    return
  }
  const items = [...picked.values()]
  const results = await send(items.map((item) => ({ reference: item.uri, destination: destinationFor(item, target) })))
  if (!results) return
  fileProblems.value = results.flatMap(({ error, code }, i) => (error ? [{ name: items[i]!.name, error, code }] : []))
  const added = items.length - fileProblems.value.length
  if (added > 0) {
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('transfers.adding.addedTransfers', { count: added }) })
  }
  // What couldn't be added stays picked, to change or try again
  items.forEach((item, i) => !results[i]!.error && picked.delete(item.uri))
  if (fileProblems.value.length === 0) open.value = false
}
</script>

<template>
  <AppDialog
    size="xl"
    v-model:open="open"
    :title="t('transfers.adding.title')"
    :description="tab === 'links' ? t('transfers.adding.linksDescription') : t('transfers.adding.filesDescription')"
  >
    <template #body>
      <UTabs v-model="tab" :items="tabs" :content="false" class="mb-4 w-full sm:max-w-xs" :aria-label="t('transfers.adding.what')" />
      <form id="new-transfer" class="form" novalidate @submit.prevent="add">
        <div class="form__panes">
          <!-- What to transfer -->
          <div class="form__pane">
            <template v-if="tab === 'links'">
              <UFormField :label="t('transfers.adding.links')" :help="t('transfers.adding.linkCount', { count: parsed.links.length })">
                <UTextarea
                  dir="auto"
                  v-model="text"
                  :rows="wide ? 8 : 4"
                  autoresize
                  :maxrows="12"
                  placeholder="https://example.com/file.iso"
                  class="w-full"
                  :ui="{ base: 'font-(family-name:--font-numeric) text-xs' }"
                  autofocus
                  @drop.prevent="onDrop"
                  @dragover.prevent
                />
              </UFormField>
              <input ref="filePicker" type="file" accept=".torrent" multiple class="hidden" tabindex="-1" aria-hidden="true" data-testid="torrent-files" @change="filesPicked" />
              <AppButton kind="link" icon="i-lucide-file-up" class="self-start p-0" :loading="keeping" @click="filePicker?.click()">{{ t('transfers.adding.torrentFile') }}</AppButton>
            </template>
            <template v-else>
              <UFormField :label="t('transfers.adding.from')">
                <USelect v-model="pickedSource" :items="sources" :placeholder="t('transfers.adding.chooseFrom')" class="w-full" />
              </UFormField>
              <AppButton kind="secondary" v-if="fromComputer" icon="i-lucide-folder-open" class="self-start" @click="pickFiles">{{ t('transfers.adding.chooseFiles') }}</AppButton>
              <LocationBrowser v-else-if="source" :location="source" :picked="pickedUris" @toggle="toggle" />
            </template>
          </div>
          <!-- Where to, and how -->
          <div class="form__pane">
            <template v-if="tab === 'links'">
              <UFormField :label="t('transfers.adding.saveTo')" :help="byRules ? t('transfers.adding.byRulesHelp') : undefined">
                <USelect v-model="pickedDestination" :items="linkDestinations" :placeholder="destinationHint" class="w-full" />
              </UFormField>
              <DestinationFolder v-model="destination" />
              <UFormField v-if="hasResolvers" :label="t('transfers.adding.resolver')" :help="resolverHelp">
                <UTabs v-model="resolver" :items="resolverChoices" :content="false" size="sm" color="neutral" role="group" :aria-label="t('transfers.adding.resolver')" data-testid="resolver" />
              </UFormField>
            </template>
            <template v-else>
              <UFormField :label="t('transfers.adding.to')">
                <USelect v-model="pickedTo" :items="targets" :placeholder="t('transfers.adding.chooseTo')" class="w-full" />
              </UFormField>
              <DestinationFolder v-model="to" />
              <UFormField v-if="toLink" :label="t('transfers.adding.link')" :help="t('transfers.adding.linkHelp')">
                <UInput v-model="link" dir="auto" placeholder="https://dav.example.com/files/" class="w-full" :ui="{ base: 'font-(family-name:--font-numeric) text-xs' }" />
              </UFormField>
            </template>
            <UFormField :label="t('transfers.adding.whenThere')" :help="writeModeHelp">
              <USelect v-model="writeMode" :items="writeModes" class="w-full" data-testid="write-mode" />
            </UFormField>
            <UFormField :label="t('transfers.details.labels')">
              <UInputTags v-model="labels" dir="auto" add-on-blur :placeholder="labels.length === 0 ? t('transfers.details.addLabel') : undefined" class="w-full" />
              <div v-if="knownLabels.length > 0" class="form__labels">
                <AppButton v-for="label in knownLabels" :key="label" kind="secondary" size="xs" icon="i-lucide-plus" @click="labels.push(label)"><bdi>{{ label }}</bdi></AppButton>
              </div>
            </UFormField>
            <div v-if="tab === 'files' && pickedItems.length > 0" class="form__picked" :aria-label="t('transfers.adding.picked')">
              <UBadge v-for="item in pickedItems" :key="item.uri" color="neutral" variant="soft" class="form__chip">
                <UIcon :name="item.isFolder ? 'i-lucide-folder' : 'i-lucide-file'" aria-hidden="true" />
                {{ item.name }}
                <AppButton kind="link" icon="i-lucide-x" size="xs" class="p-0" :aria-label="t('transfers.adding.leaveOut', { name: item.name })" @click="leaveOut(item.uri)" />
              </UBadge>
            </div>
          </div>
        </div>
        <template v-if="tab === 'links'">
          <LinkCard v-for="state in cards" :key="state.link" :state="state" :offer="offerOf(state)" :signing-in="signingIn.has(state.signInTo ?? '')" :choices="takersOf(state.link)" :resolver="chosenResolver ?? automaticOf(state.link)" @look="look(state.link)" @ask="ask(state.link, $event)" @sign-in="signInFor(state.link, $event)" />
          <ul v-if="problems.length" class="form__problems" role="alert">
            <li v-for="failed in problems" :key="failed.link"><span class="numeric">{{ failed.link }}</span>: {{ failed.error }}</li>
          </ul>
        </template>
        <ul v-else-if="fileProblems.length" class="form__problems" role="alert">
          <li v-for="failed in fileProblems" :key="failed.name"><span class="numeric">{{ failed.name }}</span>: {{ failed.error }}</li>
        </ul>
        <AppButton kind="secondary" v-if="unhandled" icon="i-lucide-puzzle" class="self-start" @click="finding = true">{{ t('transfers.adding.findPlugin', { scheme: unhandled.query }) }}</AppButton>
        <p v-if="problem" class="form__error" role="alert">{{ problem }}</p>
      </form>
      <LocationDialog v-model:open="makingLocation" @added="locationAdded" />
      <PluginCatalogDialog v-if="unhandled" v-model:open="finding" :title="t('plugins.find')" :query="unhandled.query" :description="unhandled.reason" />
    </template>
    <template #footer>
      <div class="form__actions">
        <AppButton kind="secondary" @click="open = false">{{ t('common.cancel') }}</AppButton>
        <AppButton type="submit" form="new-transfer" icon="i-lucide-plus" :loading="adding">{{ action }}</AppButton>
      </div>
    </template>
  </AppDialog>
</template>

<style scoped>
.form {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.form__panes {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: var(--space-4) var(--space-6);
}
.form__pane {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  min-width: 0;
}
@media (max-width: 639px) {
  .form__panes {
    grid-template-columns: minmax(0, 1fr);
  }
}
.form__error,
.form__problems {
  color: var(--color-danger);
}
.form__problems {
  margin: 0;
  padding-inline-start: var(--space-4);
  font-size: var(--text-xs);
  overflow-wrap: anywhere;
}
.form__labels {
  margin-top: var(--space-2);
}
.form__picked,
.form__labels {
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
