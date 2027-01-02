<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { iconOf, type LocationInfo } from '../../lib/locations'
import { draftOf, fileTypes, folderNames, ruleFrom, ruleTransferTypes, type DestinationRule, type RuleDraft } from '../../lib/rules'
import { placeOf } from '../../lib/destinations'
import { typeLooks, typeOf } from '../../lib/transfers'
import { messageOf } from '../../lib/errors'
import { useLocations } from '../../stores/locations'
import { useServer } from '../../stores/server'
import FieldGroup from '../common/FieldGroup.vue'
import LabelField from '../common/LabelField.vue'
import LocationDialog from '../locations/LocationDialog.vue'
import PasswordSaved from './PasswordSaved.vue'

// Adds or edits a rule for where transfers go: which transfers it's for, and the location and folder they go to, the
// folder with names in braces for what's known of each, which the buttons below it put in.
const open = defineModel<boolean>('open', { default: false })
const props = defineProps<{ rule: DestinationRule | null; run: (rule: DestinationRule) => Promise<void> }>()
const locations = useLocations()
const server = useServer()
const { t } = useI18n()

const draft = ref<RuleDraft>(draftOf(null, undefined))
const saving = ref(false)
const problem = ref<string | null>(null)
watch(open, (isOpen) => {
  if (!isOpen) return
  problem.value = null
  draft.value = draftOf(props.rule, locations.all.find((location) => location.uri === server.defaultDestination)?.uri ?? locations.all[0]?.uri)
}, { immediate: true })
watch(draft, () => (problem.value = null), { deep: true })

const types = computed(() => fileTypes.map((value) => ({ value, label: t(`settings.rules.types.${value}`) })))
const transferTypes = computed(() => ruleTransferTypes.map((type) => ({ value: type, label: typeLooks[typeOf({ type })].label })))
// One that's gone stays chosen, by its name, until it's taken out
const sources = computed(() => [
  ...locations.all.map((location) => ({ label: location.title, value: location.name })),
  ...draft.value.locations.filter((name) => !locations.all.some((location) => location.name === name)).map((name) => ({ label: name, value: name })),
])
const NEW = '__new__'
// A rule may save to a link, as the API allows, which stays a choice
const link = computed(() => (props.rule && !placeOf(props.rule.destination) ? props.rule.destination : null))
const choices = computed(() => [
  ...(link.value ? [{ label: link.value, value: link.value, icon: 'i-lucide-link' }] : []),
  ...locations.all.map((location) => ({ label: location.title, value: location.uri, icon: iconOf(location) })),
  { label: t('settings.transfers.newLocation'), value: NEW, icon: 'i-lucide-folder-plus' },
])
const making = ref(false)
const location = computed({
  get: () => draft.value.location,
  set: (value: string | undefined) => (value === NEW ? (making.value = true) : (draft.value.location = value)),
})
const made = (added: LocationInfo) => (draft.value.location = added.uri)

// A name goes in as a folder of its own, unless something to go beside it is typed
function put(name: string): void {
  const { folder } = draft.value
  draft.value.folder = `${folder}${folder === '' || /[/ \-_.(]$/.test(folder) ? '' : '/'}{${name}}`
}

async function save(): Promise<void> {
  if (!draft.value.location) {
    problem.value = t('transfers.adding.chooseWhereServer')
    return
  }
  saving.value = true
  try {
    await props.run(ruleFrom(draft.value, props.rule?.enabled ?? true))
    open.value = false
  } catch (error) {
    problem.value = messageOf(error)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <AppDialog size="lg" v-model:open="open" :title="rule ? t('settings.rules.edit') : t('settings.rules.add')" :description="t('settings.rules.dialogDescription')">
    <template #body>
      <form id="rule" novalidate data-testid="rule-form" @submit.prevent="save">
        <FieldGroup layout="grid">
          <UFormField class="field field--half" :label="t('settings.rules.fileTypes')">
            <USelect v-model="draft.types" :items="types" multiple :placeholder="t('settings.rules.any')" class="w-full" />
          </UFormField>
          <UFormField class="field field--half" :label="t('settings.rules.transferTypes')">
            <USelect v-model="draft.transferTypes" :items="transferTypes" multiple :placeholder="t('settings.rules.any')" class="w-full" />
          </UFormField>
          <UFormField class="field field--half" :label="t('settings.rules.sites')">
            <UInputTags v-model="draft.sites" dir="auto" add-on-blur add-on-paste placeholder="example.com" class="w-full" />
          </UFormField>
          <UFormField class="field field--half" :label="t('settings.rules.locations')" :help="t('settings.rules.locationsHelp')">
            <USelect v-model="draft.locations" :items="sources" multiple :placeholder="t('settings.rules.any')" class="w-full" />
          </UFormField>
          <UFormField class="field" :label="t('settings.rules.labels')" :help="t('settings.rules.labelsHelp')">
            <LabelField v-model="draft.labels" />
          </UFormField>
          <UFormField class="field field--half" :label="t('settings.rules.saveTo')">
            <USelect v-model="location" :items="choices" :placeholder="t('transfers.adding.chooseLocation')" class="w-full" />
            <template v-if="rule?.hasPassword && location === rule.destination" #help><PasswordSaved /></template>
          </UFormField>
          <UFormField class="field field--half" :label="t('locations.folder.label')">
            <UInput v-model="draft.folder" dir="auto" icon="i-lucide-folder" autocomplete="off" :placeholder="t('locations.folder.none')" class="w-full" />
          </UFormField>
          <div class="field names">
            <span id="rule-names" class="names__label">{{ t('settings.rules.names') }}</span>
            <div class="chips" role="group" aria-labelledby="rule-names">
              <AppButton v-for="name in folderNames" :key="name" kind="secondary" size="xs" icon="i-lucide-plus" @click="put(name)">{{ t(`settings.rules.folderNames.${name}`) }}</AppButton>
            </div>
          </div>
          <p v-if="problem" class="problem" role="alert">{{ problem }}</p>
        </FieldGroup>
      </form>
      <LocationDialog v-model:open="making" @added="made" />
    </template>
    <template #footer>
      <div class="actions">
        <AppButton kind="secondary" @click="open = false">{{ t('common.cancel') }}</AppButton>
        <AppButton type="submit" form="rule" :icon="rule ? undefined : 'i-lucide-plus'" :loading="saving">{{ rule ? t('settings.rules.save') : t('settings.rules.add') }}</AppButton>
      </div>
    </template>
  </AppDialog>
</template>

<style scoped>
.names__label {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.chips {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
  margin-top: var(--space-2);
}
.problem {
  color: var(--color-danger);
}
.actions {
  display: flex;
  flex-wrap: wrap;
  justify-content: flex-end;
  gap: var(--space-2);
  width: 100%;
}
</style>
