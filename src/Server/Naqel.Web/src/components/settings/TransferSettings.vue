<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useToast } from '@nuxt/ui/composables'
import { computed, onMounted, ref, watch } from 'vue'
import { transferErrors, transferFields, same, withTransfers, type TransferFields } from '../../lib/server-settings'
import { placeOf } from '../../lib/destinations'
import FieldGroup from '../common/FieldGroup.vue'
import DestinationFolder from '../locations/DestinationFolder.vue'
import LocationDialog from '../locations/LocationDialog.vue'
import PasswordSaved from './PasswordSaved.vue'
import { iconOf, type LocationInfo } from '../../lib/locations'
import { writeModes } from '../../lib/transfers'
import { messageOf } from '../../lib/errors'
import { useLocations } from '../../stores/locations'
import { useSettings } from '../../stores/settings'

// How many transfers run at once, together and from one site, with how many connections, how fast together, and where they go by default. The
// fields start from the settings as they're kept, and follow them while nothing is typed; saving sends them all.
const settings = useSettings()
const locations = useLocations()
const toast = useToast()
const { t } = useI18n()

const fields = ref<TransferFields | null>(null)
const kept = ref<TransferFields | null>(null)
const errors = ref<ReturnType<typeof transferErrors>>({})
const saving = ref(false)
const problem = ref<string | null>(null)

watch(
  () => settings.current,
  (current) => {
    if (!current) return
    const next = transferFields(current)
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
// The default may be a link, as the API allows, which stays a choice
const link = computed(() => (settings.current?.defaultDestination && !placeOf(settings.current.defaultDestination) ? settings.current.defaultDestination : null))
const hasPassword = computed(() => settings.current?.defaultDestinationHasPassword && fields.value?.defaultDestination === settings.current.defaultDestination)
const destinations = computed(() => [
  { label: t('settings.transfers.noDefault'), value: NONE },
  ...(link.value ? [{ label: link.value, value: link.value, icon: 'i-lucide-link' }] : []),
  ...locations.all.map((location) => ({ label: location.title, value: location.uri, icon: iconOf(location) })),
  { label: t('settings.transfers.newLocation'), value: NEW, icon: 'i-lucide-folder-plus' },
])
const destination = computed({
  get: () => placeOf(fields.value?.defaultDestination)?.location ?? fields.value?.defaultDestination ?? NONE,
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
  errors.value = fields.value ? transferErrors(fields.value) : {}
  return Object.keys(errors.value).length === 0
}

async function save(): Promise<void> {
  if (!fields.value || !settings.current || !check()) return
  saving.value = true
  problem.value = null
  try {
    await settings.save(withTransfers(settings.current, fields.value))
    // What's kept now is what was typed; the event says so too
    kept.value = { ...fields.value }
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('settings.transfers.saved') })
  } catch (error) {
    problem.value = messageOf(error)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <div v-if="!fields" class="skeleton" aria-busy="true" :aria-label="t('settings.transfers.loading')">
    <USkeleton v-for="row in 3" :key="row" class="h-14 w-full" />
  </div>
  <form v-else class="form" novalidate @submit.prevent="save">
    <FieldGroup layout="rows">
      <UFormField class="field" :label="t('settings.transfers.atOnce')" :error="errors.maxActiveTransfers">
        <UInputNumber v-model="fields.maxActiveTransfers" :min="1" class="w-full sm:max-w-60" @blur="check()" />
      </UFormField>
      <UFormField class="field" :label="t('settings.transfers.perSite')" :description="t('settings.transfers.perSiteDescription')" :error="errors.maxActiveTransfersPerHost">
        <UInputNumber v-model="fields.maxActiveTransfersPerHost" :min="0" :placeholder="t('settings.transfers.none')" class="w-full sm:max-w-60" @blur="check()" />
      </UFormField>
      <UFormField class="field" :label="t('settings.transfers.connections')" :error="errors.connectionsPerTransfer">
        <UInputNumber v-model="fields.connectionsPerTransfer" :min="1" class="w-full sm:max-w-60" @blur="check()" />
      </UFormField>
      <UFormField class="field" :label="t('settings.transfers.speedLimit')" :error="errors.speedLimit">
        <UInputNumber v-model="fields.speedLimit" :min="0" :placeholder="t('settings.transfers.none')" class="w-full sm:max-w-60" @blur="check()" />
      </UFormField>
      <UFormField class="field" :label="t('settings.transfers.defaultLocation')">
        <USelect v-model="destination" :items="destinations" class="w-full" />
        <template v-if="hasPassword" #help><PasswordSaved /></template>
      </UFormField>
      <DestinationFolder v-model="fields.defaultDestination" class="field" />
      <UFormField class="field" :label="t('settings.transfers.whenThere')">
        <URadioGroup v-model="fields.writeMode" :items="writeModes" :aria-label="t('settings.transfers.whenThere')" data-testid="write-mode" />
      </UFormField>
      <USwitch
        v-model="fields.startFollowUps"
        class="field"
        :label="t('settings.transfers.followUps')"
        :description="t('settings.transfers.followUpsDescription')"
      />
      <USwitch
        v-model="fields.checkSavedFiles"
        class="field"
        :label="t('settings.transfers.checkFiles')"
        :description="t('settings.transfers.checkFilesDescription')"
      />
      <UFormField class="field" :label="t('settings.transfers.userAgent')" :description="t('settings.transfers.userAgentDescription')">
        <UInput v-model="fields.userAgent" :placeholder="t('settings.transfers.userAgentDefault')" dir="ltr" autocomplete="off" spellcheck="false" class="w-full" />
      </UFormField>
    </FieldGroup>
    <LocationDialog v-model:open="makingLocation" @added="locationAdded" />
    <p v-if="problem" class="form__error" role="alert">{{ problem }}</p>
    <div class="form__actions">
      <AppButton kind="quiet" v-if="changed" @click="fields = { ...kept! }">{{ t('settings.transfers.undo') }}</AppButton>
      <AppButton type="submit" :loading="saving" :disabled="!changed">{{ t('settings.transfers.save') }}</AppButton>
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
.form__error {
  color: var(--color-danger);
}
.form__actions {
  display: flex;
  justify-content: flex-end;
  gap: var(--space-2);
}
</style>
