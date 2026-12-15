<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { useActiveElement, useLocalStorage, useMagicKeys, useMediaQuery, whenever } from '@vueuse/core'
import { computed, reactive, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'
import { NaqelError, type JobInfo } from '../api/client'
import AddBar from '../components/transfers/AddBar.vue'
import NewTransferDialog from '../components/transfers/NewTransferDialog.vue'
import TransferDetails from '../components/transfers/TransferDetails.vue'
import TransferList from '../components/transfers/TransferList.vue'
import TransferToolbar from '../components/transfers/TransferToolbar.vue'
import RemoveDialog from '../components/transfers/RemoveDialog.vue'
import PageHeader from '../components/layout/PageHeader.vue'
import { arrange, canPause, canResume, type JobSort } from '../lib/actions'
import { copyText } from '../lib/clipboard'
import { bytes } from '../lib/format'
import { directions, goes, jobFilters, matches, totalSize, type Direction, type JobFilter, type TransferFilter } from '../lib/jobs'
import { useDesktop } from '../stores/desktop'
import { useTransfers } from '../stores/transfers'
import { useEngines } from '../stores/engines'
import { factTitle, factValue } from '../lib/facts'
import { useLocations } from '../stores/locations'
import { useQuestions } from '../stores/questions'
import { useServer } from '../stores/server'

const route = useRoute()
const router = useRouter()
const transfers = useTransfers()
const questions = useQuestions()
const server = useServer()
const toast = useToast()
const { t, te } = useI18n()

// One engine's transfers, on its page, with what it says about itself; an engine that isn't there leads to
// every transfer
const engines = useEngines()
const engineName = computed(() => (typeof route.params.engine === 'string' ? route.params.engine : null))
const engine = computed(() => (engineName.value ? (engines.byName.get(engineName.value) ?? null) : null))
watch(
  () => [engines.loaded, engineName.value, engine.value] as const,
  ([loaded, name, known]) => {
    if (loaded && name && !known) void router.replace({ path: '/transfers', query: route.query })
  },
  { immediate: true },
)
const ofEngine = (job: JobInfo) => engineName.value === null || job.engine === engineName.value

// Every transfer, whichever way it goes, filtered on the page; the filter is in the address, so it can be linked to
const locations = useLocations()
void locations.load().catch(() => undefined)
const one = (value: unknown) => (typeof value === 'string' ? value : null)
const filter = computed<TransferFilter>(() => {
  const state = one(route.query.state)
  const way = one(route.query.direction)
  return {
    state: jobFilters.includes(state as JobFilter) ? (state as JobFilter) : 'all',
    direction: directions.includes(way as Direction) ? (way as Direction) : null,
    location: one(route.query.location),
  }
})
function setFilter(change: Partial<TransferFilter>): void {
  const next = { ...filter.value, ...change }
  const { state: _state, direction: _direction, location: _location, ...rest } = route.query
  void router.replace({
    query: {
      ...rest,
      ...(next.state === 'all' ? {} : { state: next.state }),
      ...(next.direction ? { direction: next.direction } : {}),
      ...(next.location ? { location: next.location } : {}),
    },
  })
}
const stateTabs = computed(() => {
  const going = transfers.all.filter((job) => ofEngine(job) && goes(filter.value, job))
  return jobFilters.map((state) => ({ label: t(`transfers.filters.${state}`), value: state, badge: String(going.filter((job) => matches(state, job.state)).length) }))
})
const directionItems = computed(() => [
  { label: t('transfers.directions.any'), value: 'any', icon: 'i-lucide-layers' },
  { label: t('transfers.directions.download'), value: 'download', icon: 'i-lucide-arrow-down' },
  { label: t('transfers.directions.upload'), value: 'upload', icon: 'i-lucide-arrow-up' },
  { label: t('transfers.directions.copy'), value: 'copy', icon: 'i-lucide-copy' },
])
const locationItems = computed(() => [{ label: t('transfers.everyLocation'), value: 'any' }, ...locations.all.map((location) => ({ label: location.name, value: location.name }))])
const narrowed = computed(() => filter.value.direction !== null || filter.value.location !== null)

// On a phone the state tabs are smaller, so all four fit
const narrow = useMediaQuery('(max-width: 639px)')

const search = ref('')
const sort = useLocalStorage<JobSort>('naqel-sort', 'newest')
const density = useLocalStorage<'comfortable' | 'compact'>('naqel-density', 'comfortable')
const listed = computed(() => transfers.all.filter((job) => ofEngine(job) && matches(filter.value.state, job.state) && goes(filter.value, job)))
const jobs = computed(() => arrange(listed.value, search.value, sort.value))

// The selection: only of what's shown, and cleared on another filter
const selected = reactive(new Set<string>())
watch(() => JSON.stringify(filter.value), () => selected.clear())
watch(jobs, (shown) => {
  const ids = new Set(shown.map((job) => job.id))
  for (const id of [...selected]) if (!ids.has(id)) selected.delete(id)
})
const chosen = computed(() => jobs.value.filter((job) => selected.has(job.id)))

const icons = { all: 'i-lucide-inbox', active: 'i-lucide-activity', completed: 'i-lucide-circle-check', failed: 'i-lucide-circle-x' } as const
const empty = computed(() => {
  const state = filter.value.state
  return { icon: icons[state], title: t(`transfers.empty.${state}.title`), description: te(`transfers.empty.${state}.description`) ? t(`transfers.empty.${state}.description`) : undefined }
})
const subtitle = computed(() => {
  const shown = listed.value
  if (!transfers.loaded || shown.length === 0) return undefined
  return t('transfers.count', { count: shown.length, size: bytes(totalSize(shown)) })
})

// Adding
const adding = ref(false)
const pasted = ref('')
function add(links = ''): void {
  pasted.value = links
  adding.value = true
}
// N opens New, unless typing
const keys = useMagicKeys()
const active = useActiveElement()
const typing = computed(() => ['INPUT', 'TEXTAREA', 'SELECT'].includes(active.value?.tagName ?? '') || active.value?.isContentEditable === true)
whenever(() => keys.n?.value === true && !typing.value && !adding.value, () => add())
// Links in the address, as the desktop app opens a server's page with those it was handed (?add=, one per line); they
// only fill in New, and go from the address, so reloading doesn't bring them back
watch(
  () => route.query.add,
  (links) => {
    if (typeof links !== 'string' || !links.trim()) return
    add(links)
    const { add: _, ...rest } = route.query
    void router.replace({ query: rest })
  },
  { immediate: true },
)
// Links the desktop app was handed, such as a magnet link the system opened it with
const desktop = useDesktop()
watch(
  () => desktop.handedOver,
  (links) => {
    if (!links) return
    add((desktop.takeLinks() ?? []).join('\n'))
  },
  { immediate: true },
)

// What's done with transfers, one or several; their changes show when their events come
async function attempt(what: 'pause' | 'resume' | 'remove' | 'copy', task: () => Promise<unknown>): Promise<void> {
  try {
    await task()
  } catch (error) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t(`transfers.failed.${what}`), description: error instanceof NaqelError ? error.message : String(error) })
  }
}
const pause = (list: JobInfo[]) => attempt('pause', () => Promise.all(list.filter((job) => canPause(job.state)).map((job) => transfers.pause(job.id))))
const resume = (list: JobInfo[]) => attempt('resume', () => Promise.all(list.filter((job) => canResume(job.state)).map((job) => transfers.resume(job.id))))

const removing = ref<JobInfo[]>([])
const removeOpen = ref(false)
const removeDeleting = ref(false)
function askRemove(list: JobInfo[], deleteData = false): void {
  removing.value = list
  removeDeleting.value = deleteData
  removeOpen.value = true
}
async function remove(deleteData: boolean): Promise<void> {
  const list = removing.value
  removeOpen.value = false
  await attempt('remove', () => Promise.all(list.map((job) => transfers.remove(job.id, deleteData))))
  list.forEach((job) => selected.delete(job.id))
  if (details.value && list.some((job) => job.id === details.value?.id)) detailsOpen.value = false
}

async function copy(job: JobInfo): Promise<void> {
  await attempt('copy', async () => {
    await copyText(job.reference)
    toast.add({ color: 'success', icon: 'i-lucide-copy', title: t('transfers.linkCopied') })
  })
}

// Details, of the job as it is now
const detailsId = ref<string | null>(null)
const detailsOpen = ref(false)
const details = computed(() => (detailsId.value ? (transfers.get(detailsId.value) ?? null) : null))
function openDetails(job: JobInfo): void {
  detailsId.value = job.id
  detailsOpen.value = true
}

function answer(job: JobInfo): void {
  const question = questions.forJob(job.id)
  if (question) questions.ask(question.id)
}
</script>

<template>
  <PageHeader :title="engine ? engines.titleOf(engine.name) : t('nav.transfers')" :subtitle="subtitle" :overline="engine ? t('nav.transfers') : undefined">
    <AppButton icon="i-lucide-plus" size="lg" @click="add()">{{ t('transfers.new') }} <UKbd value="N" class="ms-1 hidden sm:inline-flex" /></AppButton>
  </PageHeader>
  <dl v-if="engine && engine.facts.length > 0" class="facts" :aria-label="t('transfers.aboutEngine')" data-testid="engine-facts">
    <div v-for="fact in engine.facts" :key="fact.key" class="facts__fact">
      <dt>{{ factTitle(fact, engine.pluginId) }}</dt>
      <dd class="tabular">{{ factValue(fact, engine.pluginId) }}</dd>
    </div>
  </dl>
  <AddBar @add="add" />
  <div class="filters" role="group" :aria-label="t('transfers.show')">
    <UTabs
      :model-value="filter.state"
      :items="stateTabs"
      :content="false"
      :size="narrow ? 'sm' : 'md'"
      variant="link"
      :ui="{ list: 'border-b-0', trigger: 'px-2 sm:px-3', label: 'font-medium' }"
      :aria-label="t('transfers.byState')"
      class="filters__states"
      data-testid="states"
      @update:model-value="(state: string | number) => setFilter({ state: state as JobFilter })"
    />
    <div class="filters__more">
      <UTabs
        :model-value="filter.direction ?? 'any'"
        :items="directionItems"
        :content="false"
        size="sm"
        variant="pill"
        :ui="{ trigger: 'px-2.5', label: narrow ? 'sr-only' : undefined }"
        :aria-label="t('transfers.direction')"
        class="filters__types"
        data-testid="direction"
        @update:model-value="(way: string | number) => setFilter({ direction: way === 'any' ? null : (way as Direction) })"
      />
      <USelect
        :model-value="filter.location ?? 'any'"
        :items="locationItems"
        :aria-label="t('transfers.location')"
        class="w-44"
        data-testid="location"
        @update:model-value="(name) => setFilter({ location: name === 'any' ? null : String(name) })"
      />
    </div>
  </div>
  <TransferList
    :jobs="jobs"
    :loaded="transfers.loaded"
    :of="transfers.counts.all"
    :destination="server.defaultDestination"
    :selected="selected"
    :compact="density === 'compact'"
    @select="(id, value) => (value ? selected.add(id) : selected.delete(id))"
    @open="openDetails"
    @pause="(job) => pause([job])"
    @resume="(job) => resume([job])"
    @answer="answer"
    @copy="copy"
    @remove="(job, deleteData) => askRemove([job], deleteData)"
  >
    <template #toolbar>
      <TransferToolbar
        v-if="transfers.loaded && listed.length > 0"
        v-model:search="search"
        v-model:sort="sort"
        v-model:density="density"
        :shown="jobs.length"
        :selected="chosen.length"
        :can-pause="chosen.filter((job) => canPause(job.state)).length"
        :can-resume="chosen.filter((job) => canResume(job.state)).length"
        :failed="chosen.filter((job) => job.state === 'Failed').length"
        @select-all="(value) => (value ? jobs.forEach((job) => selected.add(job.id)) : selected.clear())"
        @pause="pause(chosen)"
        @resume="resume(chosen)"
        @remove="askRemove(chosen)"
        @clear="selected.clear()"
      />
    </template>
    <UEmpty v-if="jobs.length === 0 && search" icon="i-lucide-search-x" :title="t('transfers.empty.search.title')" :description="t('transfers.empty.search.description', { search })" variant="naked" class="py-12" />
    <UEmpty
      v-else-if="jobs.length === 0 && narrowed"
      icon="i-lucide-filter-x"
      :title="t('transfers.empty.narrowed.title')"
      :actions="[{ label: t('transfers.empty.narrowed.action'), color: 'neutral', variant: 'outline', onClick: () => setFilter({ direction: null, location: null }) }]"
      variant="naked"
      class="py-12"
    />
    <UEmpty v-else-if="jobs.length === 0" v-bind="empty" variant="naked" size="lg" class="py-12" />
  </TransferList>

  <NewTransferDialog v-model:open="adding" :links="pasted" />
  <RemoveDialog v-model:open="removeOpen" :jobs="removing" :key="removeDeleting ? 'delete' : 'keep'" :delete-data="removeDeleting" @remove="remove" />
  <TransferDetails v-model:open="detailsOpen" :job="details" @remove="details && askRemove([details])" @show="(id) => (detailsId = id)" />
</template>

<style scoped>
/* What an engine says about itself, as a colophon between fine rules: small capitals, and figures in the numeric font */
.facts {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  gap: var(--space-2) var(--space-4);
  margin: calc(-1 * var(--space-2)) 0 var(--space-5);
  padding: var(--space-2) 0;
  border-bottom: var(--line-thin) solid var(--color-border);
}
.facts__fact {
  display: flex;
  gap: var(--space-2);
  align-items: baseline;
}
.facts__fact + .facts__fact::before {
  content: '✦';
  margin-inline-end: var(--space-2);
  color: var(--color-accent);
  font-size: var(--text-2xs);
}
.facts__fact dt {
  color: var(--color-text-muted);
  font-size: var(--text-2xs);
  font-weight: var(--weight-medium);
  letter-spacing: var(--tracking-caps);
  text-transform: uppercase;
}
.facts__fact dd {
  margin: 0;
  font-family: var(--font-numeric);
  font-stretch: var(--font-numeric-stretch);
  font-size: var(--text-xs);
  font-weight: var(--weight-medium);
}
.filters {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  justify-content: space-between;
  gap: var(--space-3);
  margin-bottom: var(--space-3);
}
.filters__more {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
}
</style>
