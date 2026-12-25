<script setup lang="ts">
import { useMediaQuery } from '@vueuse/core'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useDestinationChoices } from '../../composables/useDestinationChoices'
import { useLinkInspections } from '../../composables/useLinkInspections'
import { useLinkResolvers } from '../../composables/useLinkResolvers'
import { useSignIn } from '../../composables/useSignIn'
import { translatePlugin } from '../../i18n/plugins'
import { parseLinks } from '../../lib/actions'
import { messageOf } from '../../lib/errors'
import type { Added } from '../../lib/jobs'
import { notAdded, type ExposedTab, type NotAdded, type ToAdd } from '../../lib/new-transfers'
import { catalogQueryFor } from '../../lib/plugins'
import { useDesktop } from '../../stores/desktop'
import { useResolvers } from '../../stores/resolvers'
import { useServer } from '../../stores/server'
import { useSettings } from '../../stores/settings'
import { useTransfers } from '../../stores/transfers'
import DestinationFolder from '../locations/DestinationFolder.vue'
import LocationDialog from '../locations/LocationDialog.vue'
import LinkCard from './LinkCard.vue'
import NewNotAdded from './NewNotAdded.vue'
import NewPanes from './NewPanes.vue'

// The links of New to download, pasted, typed or dropped, one per line, and torrent files of this device; where they go, a
// location and a folder in it, or by the rules, and by which resolver; and below them a card for each link its resolver has
// something to say about. It starts with the links handed over (links), and those handed over later join them. What's the same
// for files is in its slot
const props = defineProps<{ links?: string }>()
const problem = defineModel<string | null>('problem', { required: true })
const transfers = useTransfers()
const settings = useSettings()
const server = useServer()
const desktop = useDesktop()
const resolvers = useResolvers()
const { t } = useI18n()

// In a field as tall as what's beside it, or short where that's below it
const wide = useMediaQuery('(min-width: 640px)')
const text = ref(props.links ?? '')
const join = (more: string) => (text.value = [text.value.trim(), more.trim()].filter(Boolean).join('\n'))
watch(() => props.links, (links) => links && join(links))
const parsed = computed(() => parseLinks(text.value))
const links = computed(() => parsed.value.links)

// Where they go: where the rules say, once there are some, or the default location, until another is chosen
const RULES = '__rules__'
const { destinations, first, choiceOf, making, made } = useDestinationChoices()
const hasRules = computed(() => settings.current?.rules.some((rule) => rule.enabled) ?? false)
const choices = computed(() => [...(hasRules.value ? [{ label: t('transfers.adding.useRules'), value: RULES, icon: 'i-lucide-route' }] : []), ...destinations.value])
const chosen = ref<string | undefined>()
const destination = computed({
  get: () => chosen.value ?? (hasRules.value ? RULES : (server.defaultDestination ?? first.value)),
  set: (value: string | undefined) => (chosen.value = value),
})
const picked = choiceOf(destination)
const saveToHint = computed(() => (desktop.available ? t('transfers.adding.chooseFolderOrLocation') : t('transfers.adding.chooseLocation')))
const byRules = computed(() => destination.value === RULES)

// Which resolver gets the links, a segment for each that takes one of them: Automatic, each link to the first that takes it,
// or one chosen for all; one that takes any link, such as yt-dlp, takes pages of sites it doesn't list, and another refuses
// what it doesn't take, saying why. The field is there before the links are, so nothing moves as they're typed
const AUTOMATIC = '__automatic__'
const resolver = ref(AUTOMATIC)
const hasResolvers = computed(() => resolvers.all.length > 1)
const { choices: takers, known, takersOf, automaticOf } = useLinkResolvers(links)
const chosenResolver = computed(() => (resolver.value === AUTOMATIC ? undefined : resolver.value))
const resolverChoices = computed(() => [{ label: t('transfers.adding.automatic'), value: AUTOMATIC }, ...takers.value.map((name) => ({ label: resolvers.titleOf(name), value: name }))])
const resolverHelp = computed(() =>
  !chosenResolver.value
    ? t('transfers.adding.automaticHelp')
    : resolvers.all.find((each) => each.name === chosenResolver.value)?.acceptsAnyLink
      ? t('transfers.adding.resolverHelp')
      : t('transfers.adding.resolverOwnLinks'),
)
// One that takes none of the links any more isn't kept
watch([takers, known], () => {
  if (chosenResolver.value && known.value && !takers.value.includes(chosenResolver.value)) resolver.value = AUTOMATIC
})

// Each link's resolver looks at it as it's typed, and asks for its transfer with a form of its own, such as a video's
// qualities; one it has nothing to say about, such as a file's, shows nothing
const { shown: cards, look, offerOf, ask, transfersOf, unchosen } = useLinkInspections(links, chosenResolver, takersOf)
// One that needs an account is signed in to from its card; every card that waited for that account is looked at again
const { signingIn, signIn } = useSignIn()
async function signInFor(link: string, service: string): Promise<void> {
  if (await signIn(service, link)) cards.value.filter((card) => card.signInTo === service).forEach((card) => look(card.link))
}

// A torrent file of this device, which a server can't read by itself, is kept with it, and goes on as a link
const filePicker = ref<HTMLInputElement | null>(null)
const keeping = ref(false)
async function keepFiles(files: Iterable<File>): Promise<void> {
  keeping.value = true
  problem.value = null
  try {
    for (const file of files) join(await transfers.storeFile(file))
  } catch (failure) {
    problem.value = messageOf(failure)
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
function onDrop(event: DragEvent): void {
  if (event.dataTransfer?.files.length) void keepFiles([...event.dataTransfer.files])
  else join(event.dataTransfer?.getData('text/uri-list') || event.dataTransfer?.getData('text/plain') || '')
}

// What was wrong goes once something it was about changes
watch([text, destination, resolver], () => (problem.value = null))

// A link is one transfer, or one for each of what it holds
const downloads = computed(() => links.value.map((link) => ({ link, transfers: transfersOf(link) })))
const count = computed(() => downloads.value.reduce((sum, { transfers }) => sum + transfers.length, 0))
const failed = ref<NotAdded[]>([])
// A plugin for the first link nothing handles
const search = computed(() => {
  const link = failed.value.find(({ code }) => code === 'UnsupportedLink')?.what
  return link ? catalogQueryFor(link) : null
})

function toAdd(): ToAdd {
  if (links.value.length === 0) {
    return { problem: parsed.value.invalid.length > 0 ? t('transfers.adding.notALink', { text: parsed.value.invalid[0] }) : t('transfers.adding.noLinks') }
  }
  if (!destination.value) return { problem: desktop.available ? t('transfers.adding.chooseWhere') : t('transfers.adding.chooseWhereServer') }
  // A torrent of which no file is chosen, or a playlist of which no video is, has nothing to download
  const none = unchosen()
  if (none) return { problem: t('transfers.adding.chooseSome', { what: translatePlugin(none.pluginId, `jobSettings.${none.block.key}.title`, none.block.title), link: none.link }) }
  const target = byRules.value ? undefined : destination.value
  return { transfers: downloads.value.flatMap(({ transfers }) => transfers.map((transfer) => ({ ...transfer, destination: target }))), resolver: chosenResolver.value }
}

function settle(results: readonly Added[]): void {
  failed.value = notAdded(downloads.value, results)
  if (failed.value.length > 0) text.value = failed.value.map(({ what }) => what).join('\n')
}

defineExpose<ExposedTab>({ count, toAdd, settle })
</script>

<template>
  <div class="links">
    <NewPanes>
      <template #what>
        <UFormField :label="t('transfers.adding.links')" :help="t('transfers.adding.linkCount', { count: links.length })">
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
      <template #how>
        <UFormField :label="t('transfers.adding.saveTo')" :help="byRules ? t('transfers.adding.useRulesHelp') : undefined">
          <USelect v-model="picked" :items="choices" :placeholder="saveToHint" class="w-full" />
        </UFormField>
        <DestinationFolder v-model="destination" />
        <UFormField v-if="hasResolvers" :label="t('transfers.adding.resolver')" :help="resolverHelp">
          <UTabs v-model="resolver" :items="resolverChoices" :content="false" size="sm" color="neutral" role="group" :aria-label="t('transfers.adding.resolver')" data-testid="resolver" />
        </UFormField>
        <slot />
      </template>
    </NewPanes>
    <LinkCard
      v-for="state in cards"
      :key="state.link"
      :state="state"
      :offer="offerOf(state)"
      :signing-in="signingIn.has(state.signInTo ?? '')"
      :choices="takersOf(state.link)"
      :resolver="chosenResolver ?? automaticOf(state.link)"
      @look="look(state.link)"
      @ask="ask(state.link, $event)"
      @sign-in="signInFor(state.link, $event)"
    />
    <NewNotAdded :failed="failed" :search="search" :reason="t('transfers.adding.unhandledLinks', { scheme: search ?? '' })" />
    <LocationDialog v-model:open="making" @added="made" />
  </div>
</template>

<style scoped>
.links {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
</style>
