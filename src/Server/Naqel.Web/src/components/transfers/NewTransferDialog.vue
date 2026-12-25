<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { computed, onScopeDispose, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { messageOf } from '../../lib/errors'
import { writeModes, type Added, type WriteMode } from '../../lib/jobs'
import type { NewTab, ToAdd } from '../../lib/new-transfers'
import { useLocations } from '../../stores/locations'
import { useSettings } from '../../stores/settings'
import { useTransfers } from '../../stores/transfers'
import NewFiles from './NewFiles.vue'
import NewLinks from './NewLinks.vue'

// Starts transfers, one action for every way (9c): Links downloads links (NewLinks), and Files sends files and folders
// (NewFiles); each says what it has to add, and what it all does with files that are there, and its labels, are chosen here.
// Whether that's a download, an upload or a copy follows from where they go. Each opening starts anew, with the links handed
// over (links), and those handed over while it's open join them
const open = defineModel<boolean>('open', { default: false })
const props = defineProps<{ links?: string }>()
const transfers = useTransfers()
const locations = useLocations()
const settings = useSettings()
const toast = useToast()
const { t } = useI18n()

const tab = ref<'links' | 'files'>('links')
const tabs = computed(() => [
  { label: t('transfers.adding.links'), value: 'links', icon: 'i-lucide-link' },
  { label: t('transfers.adding.files'), value: 'files', icon: 'i-lucide-files' },
])
const shown = ref<NewTab | null>(null)
const problem = ref<string | null>(null)
watch(tab, () => (problem.value = null))

// What these transfers do with a file that's there: the setting's, until another is chosen here
const chosenMode = ref<WriteMode | undefined>()
const writeMode = computed({
  get: () => chosenMode.value ?? settings.current?.writeMode ?? 'KeepBoth',
  set: (mode: WriteMode) => (chosenMode.value = mode),
})
const writeModeHelp = computed(() => writeModes.find((mode) => mode.value === writeMode.value)?.description)

// The labels these get, which rules can go by; those transfers have already are there to choose
const labels = ref<string[]>([])
const knownLabels = computed(() => [...new Set([...(settings.current?.rules ?? []).flatMap((rule) => rule.labels), ...transfers.all.flatMap((job) => job.labels)])].filter((label) => !labels.value.includes(label)).slice(0, 6))

// Also when it's open from the start, as when links handed over open the transfers with it
const opened = ref(0)
watch([open, () => props.links], ([isOpen, links], [wasOpen] = [false, undefined]) => {
  if (!isOpen || (wasOpen && !links)) return
  tab.value = 'links'
  if (wasOpen) return
  opened.value++
  problem.value = null
  chosenMode.value = undefined
  labels.value = []
  void locations.load().catch(() => undefined)
}, { immediate: true })

const action = computed(() => {
  // Nothing chosen yet still says what it will add, as one
  const count = Math.max(1, shown.value?.count ?? 0)
  return tab.value === 'links' ? t('transfers.adding.addDownloads', { count }) : t('transfers.adding.addTransfers', { count })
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
async function send({ transfers: items, resolver }: Exclude<ToAdd, { problem: string }>): Promise<Added[] | null> {
  const stopped = (sending = new AbortController()).signal
  adding.value = true
  try {
    return await transfers.addAll(items, { writeMode: writeMode.value, resolver, labels: labels.value }, stopped)
  } catch (failure) {
    if (!stopped.aborted) problem.value = messageOf(failure)
    return null
  } finally {
    if (!stopped.aborted) adding.value = false
  }
}

async function add(): Promise<void> {
  const from = shown.value
  if (adding.value || !from) return
  problem.value = null
  const what = tab.value
  const asked = from.toAdd()
  if ('problem' in asked) {
    problem.value = asked.problem
    return
  }
  const results = await send(asked)
  if (!results) return
  from.settle(results)
  const added = results.filter(({ error }) => !error).length
  if (added > 0) {
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t(what === 'links' ? 'transfers.adding.addedDownloads' : 'transfers.adding.addedTransfers', { count: added }) })
  }
  if (added === results.length) open.value = false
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
        <!-- What's typed and picked in one stays while the other shows -->
        <KeepAlive :key="opened">
          <component :is="tab === 'links' ? NewLinks : NewFiles" ref="shown" v-model:problem="problem" v-bind="tab === 'links' ? { links } : {}">
            <UFormField :label="t('transfers.adding.whenThere')" :help="writeModeHelp">
              <USelect v-model="writeMode" :items="writeModes" class="w-full" data-testid="write-mode" />
            </UFormField>
            <UFormField :label="t('transfers.details.labels')">
              <UInputTags v-model="labels" dir="auto" add-on-blur :placeholder="labels.length === 0 ? t('transfers.details.addLabel') : undefined" class="w-full" />
              <div v-if="knownLabels.length > 0" class="form__labels">
                <AppButton v-for="label in knownLabels" :key="label" kind="secondary" size="xs" icon="i-lucide-plus" @click="labels.push(label)"><bdi>{{ label }}</bdi></AppButton>
              </div>
            </UFormField>
          </component>
        </KeepAlive>
        <p v-if="problem" class="form__error" role="alert">{{ problem }}</p>
      </form>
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
.form__error {
  color: var(--color-danger);
}
.form__labels {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
  margin-top: var(--space-2);
}
.form__actions {
  display: flex;
  justify-content: flex-end;
  gap: var(--space-2);
  width: 100%;
}
</style>
