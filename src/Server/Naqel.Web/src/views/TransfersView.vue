<script setup lang="ts">
import { useActiveElement, useLocalStorage, useMagicKeys, useMediaQuery, whenever } from '@vueuse/core'
import { computed, onMounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'
import type { JobInfo } from '../api/client'
import PageHeader from '../components/layout/PageHeader.vue'
import AddBar from '../components/transfers/AddBar.vue'
import GroupTabs from '../components/transfers/GroupTabs.vue'
import NewTransferDialog from '../components/transfers/NewTransferDialog.vue'
import RemoveDialog from '../components/transfers/RemoveDialog.vue'
import TransferDetails from '../components/transfers/TransferDetails.vue'
import TransferFilters from '../components/transfers/TransferFilters.vue'
import TransferGroup from '../components/transfers/TransferGroup.vue'
import TransferTable from '../components/transfers/TransferTable.vue'
import PageSheet from '../components/common/PageSheet.vue'
import { provideTransferActions } from '../composables/useTransferActions'
import { useWide } from '../composables/useWide'
import { arrange, search as found, type JobSort } from '../lib/actions'
import { byGroup, groups, type Group } from '../lib/groups'
import { matches, transferTypes, type TransferFilter, type TransferType } from '../lib/jobs'
import { useDesktop } from '../stores/desktop'
import { useSpeeds } from '../stores/speeds'
import { useTransfers } from '../stores/transfers'

// Every transfer, whatever its type and engine, in groups by what they need: the user, nothing, their turn, or nothing
// any more. The page shows the first of each; one group by itself, with all of its, is in the address, as is what's
// filtered, so it can be linked to.
const route = useRoute()
const router = useRouter()
const transfers = useTransfers()
const actions = provideTransferActions()
const { t } = useI18n()
const wide = useWide()
const narrow = useMediaQuery('(max-width: 639px)')

const speeds = useSpeeds()
onMounted(() => void speeds.load().catch(() => undefined))

const one = (value: unknown) => (typeof value === 'string' ? value : null)
const group = computed(() => groups.find((each) => each === one(route.query.group)) ?? null)
const filter = computed<TransferFilter>({
  get: () => ({ type: transferTypes.find((type) => type === one(route.query.type)) ?? null, location: one(route.query.location) }),
  set: ({ type, location }) => {
    const { type: _type, location: _location, ...rest } = route.query
    void router.replace({ query: { ...rest, ...(type ? { type: type satisfies TransferType } : {}), ...(location ? { location } : {}) } })
  },
})
const search = ref('')
const sort = useLocalStorage<JobSort>('naqel-transfers-sort', 'default')
const matching = computed(() => byGroup(found(transfers.all.filter((job) => matches(filter.value, job)), search.value)))
const grouped = computed(() => Object.fromEntries(groups.map((each) => [each, arrange(matching.value[each], each, sort.value)])) as Record<Group, JobInfo[]>)
const counts = computed(() => Object.fromEntries(groups.map((each) => [each, grouped.value[each].length])) as Record<Group, number>)
const some = computed(() => groups.some((each) => counts.value[each] > 0))
const narrowed = computed(() => search.value.trim() !== '' || filter.value.type !== null || filter.value.location !== null)
// How many of each group the page shows before all of them
const limits: Record<Group, number> = { attention: 5, 'in-progress': 10, queue: 5, completed: 5 }

function clear(): void {
  search.value = ''
  filter.value = { type: null, location: null }
}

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
</script>

<template>
  <div class="page">
    <AddBar v-if="wide" @add="add" />
    <PageHeader :title="t('nav.transfers')">
      <TransferFilters v-if="transfers.all.length > 0" v-model:filter="filter" v-model:search="search" v-model:sort="sort" :narrow="narrow" />
    </PageHeader>
    <AddBar v-if="!wide" @add="add" />
    <GroupTabs v-if="group" :current="group" :counts="counts" />

    <PageSheet v-if="!transfers.loaded" :label="t('transfers.loading')" aria-busy="true">
      <div v-for="row in 4" :key="row" class="loading">
        <USkeleton class="h-4 w-2/5" />
        <USkeleton class="h-3 w-3/5" />
      </div>
    </PageSheet>
    <div v-else class="groups" data-testid="jobs">
      <TransferTable v-if="group && counts[group] > 0" :key="group" :group="group" :jobs="grouped[group]" :queued="grouped.queue" />
      <template v-if="!group">
        <template v-for="each in groups" :key="each">
          <TransferGroup v-if="counts[each] > 0" :group="each" :jobs="grouped[each]" :queued="grouped.queue" :limit="limits[each]" />
        </template>
      </template>
      <PageSheet v-if="group ? counts[group] === 0 : !some" :label="t('nav.transfers')">
        <UEmpty
          v-if="narrowed"
          icon="i-lucide-filter-x"
          :title="t('transfers.empty.narrowed.title')"
          :actions="[{ label: t('transfers.empty.narrowed.action'), color: 'neutral', variant: 'outline', onClick: clear }]"
          variant="naked"
          class="py-12"
        />
        <UEmpty v-else-if="group && transfers.all.length > 0" icon="i-lucide-inbox" :title="t(`transfers.empty.${group}.title`)" variant="naked" class="py-12" />
        <UEmpty v-else icon="i-lucide-inbox" :title="t('transfers.empty.none.title')" :description="t('transfers.empty.none.description')" variant="naked" size="lg" class="py-12" />
      </PageSheet>
    </div>

    <NewTransferDialog v-model:open="adding" :links="pasted" />
    <RemoveDialog v-model:open="actions.removeOpen.value" :jobs="actions.removing.value.jobs" :delete-data="actions.removing.value.deleteData" @remove="actions.remove" />
    <TransferDetails />
  </div>
</template>

<style scoped>
.loading {
  display: flex;
  flex-direction: column;
  justify-content: center;
  gap: var(--space-2);
  height: var(--row-height);
  margin-inline: var(--space-4);
}
.loading + .loading {
  border-top: var(--line-thin) solid var(--color-divider);
}
</style>
