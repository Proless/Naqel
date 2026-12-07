<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { computed, onMounted, ref, watch } from 'vue'
import { NaqelError } from '../../api/client'
import { downloadErrors, downloadFields, same, withDownloads, type DownloadFields } from '../../lib/server-settings'
import AddLocationDialog from '../locations/AddLocationDialog.vue'
import type { LocationInfo } from '../../lib/locations'
import { useLocations } from '../../stores/locations'
import { useSettings } from '../../stores/settings'

// How many downloads run at once, with how many connections, how fast together, and where they go by default. The
// fields start from the settings as they're kept, and follow them while nothing is typed; saving sends them all.
const settings = useSettings()
const locations = useLocations()
const toast = useToast()

const fields = ref<DownloadFields | null>(null)
const kept = ref<DownloadFields | null>(null)
const errors = ref<ReturnType<typeof downloadErrors>>({})
const saving = ref(false)
const problem = ref<string | null>(null)

watch(
  () => settings.current,
  (current) => {
    if (!current) return
    const next = downloadFields(current)
    // A change from elsewhere shows, unless something's typed that it would undo
    if (!fields.value || !kept.value || same(fields.value, kept.value)) fields.value = { ...next }
    kept.value = next
  },
  { immediate: true },
)
onMounted(() => void locations.load().catch(() => undefined))

const changed = computed(() => fields.value !== null && kept.value !== null && !same(fields.value, kept.value))
const NONE = '__none__'
// A location can be made here, and is then the one chosen, to save with the rest
const NEW = '__new__'
const destinations = computed(() => [
  { label: 'None: each download says where it goes', value: NONE },
  ...locations.all.map((location) => ({ label: `${location.name} · ${location.uri}`, value: location.uri })),
  { label: 'New location…', value: NEW, icon: 'i-lucide-folder-plus' },
])
const destination = computed({
  get: () => fields.value?.defaultDestination ?? NONE,
  set: (value: string) => {
    if (value === NEW) makingLocation.value = true
    else if (fields.value) fields.value.defaultDestination = value === NONE ? null : value
  },
})
const makingLocation = ref(false)
function locationAdded(location: LocationInfo): void {
  if (fields.value) fields.value.defaultDestination = location.uri
}

function check(): boolean {
  errors.value = fields.value ? downloadErrors(fields.value) : {}
  return Object.keys(errors.value).length === 0
}

async function save(): Promise<void> {
  if (!fields.value || !settings.current || !check()) return
  saving.value = true
  problem.value = null
  try {
    await settings.save(withDownloads(settings.current, fields.value))
    // What's kept now is what was typed; the event says so too
    kept.value = { ...fields.value }
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: 'Settings saved' })
  } catch (error) {
    problem.value = error instanceof NaqelError ? error.message : String(error)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <div v-if="!fields" class="skeleton" aria-busy="true" aria-label="Loading settings">
    <USkeleton v-for="row in 3" :key="row" class="h-14 w-full" />
  </div>
  <form v-else class="form" novalidate @submit.prevent="save">
    <div class="form__row">
      <UFormField label="Transfers at once" help="How many transfer at the same time; the others wait." :error="errors.maxActiveJobs">
        <UInputNumber v-model="fields.maxActiveJobs" :min="1" class="w-full" @blur="check()" />
      </UFormField>
      <UFormField label="Connections per transfer" help="Unless a transfer says otherwise." :error="errors.connectionsPerJob">
        <UInputNumber v-model="fields.connectionsPerJob" :min="1" class="w-full" @blur="check()" />
      </UFormField>
    </div>
    <UFormField label="Speed limit" help="KB/s for all transfers together; empty for none." :error="errors.speedLimit">
      <UInputNumber v-model="fields.speedLimit" :min="0" placeholder="None" class="w-full sm:max-w-60" @blur="check()" />
    </UFormField>
    <UFormField label="Default location" help="Where a download goes when it's added without one, such as through the API.">
      <USelect v-model="destination" :items="destinations" class="w-full" />
    </UFormField>
    <USwitch
      v-model="fields.handOverToEngines"
      label="Continue files another engine takes"
      description="A torrent file that finishes downloading continues as a torrent, into the same location. The file stays."
    />
    <AddLocationDialog v-model:open="makingLocation" @added="locationAdded" />
    <p v-if="problem" class="form__error" role="alert">{{ problem }}</p>
    <div class="form__actions">
      <UButton v-if="changed" color="neutral" variant="ghost" @click="fields = { ...kept! }">Undo changes</UButton>
      <UButton type="submit" :loading="saving" :disabled="!changed">Save</UButton>
    </div>
  </form>
</template>

<style scoped>
.skeleton,
.form {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.form__row {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: var(--space-4);
}
.form__error {
  color: var(--color-danger);
}
.form__actions {
  display: flex;
  justify-content: flex-end;
  gap: var(--space-2);
}
@media (max-width: 639px) {
  .form__row {
    grid-template-columns: 1fr;
  }
}
</style>
