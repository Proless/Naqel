<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { useActiveElement, useLocalStorage, useMagicKeys, whenever } from '@vueuse/core'
import { computed, reactive, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { NaqelError, type JobInfo } from '../api/client'
import AddBar from '../components/downloads/AddBar.vue'
import AddDownloadDialog from '../components/downloads/AddDownloadDialog.vue'
import DownloadDetails from '../components/downloads/DownloadDetails.vue'
import DownloadList from '../components/downloads/DownloadList.vue'
import DownloadToolbar from '../components/downloads/DownloadToolbar.vue'
import RemoveDialog from '../components/downloads/RemoveDialog.vue'
import PageHeader from '../components/layout/PageHeader.vue'
import { arrange, canPause, canResume, type JobSort } from '../lib/actions'
import { copyText } from '../lib/clipboard'
import { bytes } from '../lib/format'
import { totalSize, type JobFilter } from '../lib/jobs'
import { useDesktop } from '../stores/desktop'
import { useDownloads } from '../stores/downloads'
import { useQuestions } from '../stores/questions'
import { useServer } from '../stores/server'

const route = useRoute()
const router = useRouter()
const downloads = useDownloads()
const questions = useQuestions()
const server = useServer()
const toast = useToast()

const filter = computed(() => route.params.filter as JobFilter)
const search = ref('')
const sort = useLocalStorage<JobSort>('naqel-sort', 'newest')
const density = useLocalStorage<'comfortable' | 'compact'>('naqel-density', 'comfortable')
const jobs = computed(() => arrange(downloads.filtered(filter.value), search.value, sort.value))

// The selection: only of what's shown, and cleared on another filter
const selected = reactive(new Set<string>())
watch(filter, () => selected.clear())
watch(jobs, (shown) => {
  const ids = new Set(shown.map((job) => job.id))
  for (const id of [...selected]) if (!ids.has(id)) selected.delete(id)
})
const chosen = computed(() => jobs.value.filter((job) => selected.has(job.id)))

const titles: Record<JobFilter, string> = { all: 'All downloads', active: 'Active', completed: 'Completed', failed: 'Failed' }
const empty = {
  all: { icon: 'i-lucide-inbox', title: 'No downloads yet', description: 'Paste a link above, or add one with New download.' },
  active: { icon: 'i-lucide-activity', title: 'Nothing is downloading', description: 'Downloads that wait, run or are paused show here.' },
  completed: { icon: 'i-lucide-circle-check', title: 'Nothing has finished yet', description: 'Finished downloads show here.' },
  failed: { icon: 'i-lucide-circle-x', title: 'Nothing has failed', description: 'Downloads that fail show here, with why.' },
}
const subtitle = computed(() => {
  const shown = downloads.filtered(filter.value)
  if (!downloads.loaded || shown.length === 0) return undefined
  return `${shown.length} ${shown.length === 1 ? 'item' : 'items'} · ${bytes(totalSize(shown))} total`
})

// Adding
const adding = ref(false)
const pasted = ref('')
function add(links = ''): void {
  pasted.value = links
  adding.value = true
}
// N opens New download, unless typing
const keys = useMagicKeys()
const active = useActiveElement()
const typing = computed(() => ['INPUT', 'TEXTAREA', 'SELECT'].includes(active.value?.tagName ?? '') || active.value?.isContentEditable === true)
whenever(() => keys.n?.value === true && !typing.value && !adding.value, () => add())
// Links in the address, as the desktop app opens a server's page with those it was handed (?add=, one per line); they
// only fill in New download, and go from the address, so reloading doesn't bring them back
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

// What's done with downloads, one or several; their changes show when their events come
async function attempt(what: string, task: () => Promise<unknown>): Promise<void> {
  try {
    await task()
  } catch (error) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: `Couldn't ${what}`, description: error instanceof NaqelError ? error.message : String(error) })
  }
}
const pause = (list: JobInfo[]) => attempt('pause', () => Promise.all(list.filter((job) => canPause(job.state)).map((job) => downloads.pause(job.id))))
const resume = (list: JobInfo[]) => attempt('resume', () => Promise.all(list.filter((job) => canResume(job.state)).map((job) => downloads.resume(job.id))))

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
  await attempt('remove', () => Promise.all(list.map((job) => downloads.remove(job.id, deleteData))))
  list.forEach((job) => selected.delete(job.id))
  if (details.value && list.some((job) => job.id === details.value?.id)) detailsOpen.value = false
}

async function copy(job: JobInfo): Promise<void> {
  await attempt('copy the link', async () => {
    await copyText(job.reference)
    toast.add({ color: 'success', icon: 'i-lucide-copy', title: 'Link copied' })
  })
}

// Details, of the job as it is now
const detailsId = ref<string | null>(null)
const detailsOpen = ref(false)
const details = computed(() => (detailsId.value ? (downloads.get(detailsId.value) ?? null) : null))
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
  <PageHeader :title="titles[filter]" :subtitle="subtitle">
    <UButton icon="i-lucide-plus" size="lg" @click="add()">New download <UKbd value="N" class="ms-1 hidden sm:inline-flex" /></UButton>
  </PageHeader>
  <AddBar @add="add" />
  <DownloadList
    :jobs="jobs"
    :loaded="downloads.loaded"
    :of="downloads.counts.all"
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
      <DownloadToolbar
        v-if="downloads.loaded && downloads.filtered(filter).length > 0"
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
    <UEmpty v-if="jobs.length === 0 && search" icon="i-lucide-search-x" title="Nothing matches" :description="`No download here has “${search}” in its name or link.`" variant="naked" class="py-12" />
    <UEmpty v-else-if="jobs.length === 0" v-bind="empty[filter]" variant="naked" size="lg" class="py-12" />
  </DownloadList>

  <AddDownloadDialog v-model:open="adding" :links="pasted" />
  <RemoveDialog v-model:open="removeOpen" :jobs="removing" :key="removeDeleting ? 'delete' : 'keep'" :delete-data="removeDeleting" @remove="remove" />
  <DownloadDetails v-model:open="detailsOpen" :job="details" @remove="details && askRemove([details])" />
</template>
