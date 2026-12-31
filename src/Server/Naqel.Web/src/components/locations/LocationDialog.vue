<script setup lang="ts">
import FieldGroup from '../common/FieldGroup.vue'
import { useI18n } from 'vue-i18n'
import { useToast } from '@nuxt/ui/composables'
import { computed, nextTick, ref, useTemplateRef, watch } from 'vue'
import SettingField from '../settings/SettingField.vue'
import { NaqelError } from '../../api/client'
import { locationTitleError, shortNameError, shortNameFor, type LocationInfo } from '../../lib/locations'
import { wideFields } from '../../lib/field-layout'
import { draftOf, serverChanged, settingError, shownDrafts, valuesOf, type SettingDraft } from '../../lib/settings'
import { messageOf } from '../../lib/errors'
import { useDesktop } from '../../stores/desktop'
import { useLocations } from '../../stores/locations'
import { useLocationTest } from '../../composables/useLocationTest'
import { useServer } from '../../stores/server'
import { translateSetting } from '../../i18n/plugins'

// Adds a storage location, or changes one: a name, the kind of storage with the settings it needs, such as a folder's
// path. Its kind stays once it's added, as does its short name, the one in links, which is made from its name unless the
// user types one, so it can be called something else later; a secret is never shown, and left empty, it's kept. Checked on leaving a field and on saving,
// then by the server. It opens from Locations, and for a new one from wherever a location is chosen, which goes on
// with the one added.
const open = defineModel<boolean>('open', { default: false })
const props = withDefaults(defineProps<{ location?: LocationInfo | null }>(), { location: null })
const emit = defineEmits<{ added: [location: LocationInfo] }>()
const locations = useLocations()
const server = useServer()
const desktop = useDesktop()
const toast = useToast()
const { t } = useI18n()

const name = ref('')
// The short name typed, or null while it follows the name
const typedShortName = ref<string | null>(null)
const kind = ref<string | undefined>()
const drafts = ref<SettingDraft[]>([])
const errors = ref<{ name?: string | null; shortName?: string | null; settings: Record<string, string | null>; form?: string | null }>({ settings: {} })
// How many transfers may use it at once, empty for what the settings say
const limit = ref<number | null>(null)
const saving = ref(false)
const { running: testing, testSettings } = useLocationTest()

const taken = computed(() => locations.all.map((each) => each.name))
const shortName = computed({
  get: () => typedShortName.value ?? shortNameFor(name.value, taken.value),
  // Emptied, it's made from the name again once it's left
  set: (value: string) => (typedShortName.value = value),
})

// The settings that apply with what's typed
const shown = computed(() => shownDrafts(drafts.value))
const otherServer = computed(() => serverChanged(drafts.value))
const wide = computed(() => wideFields(shown.value.map((draft) => draft.definition)))

const kindChoices = computed(() => locations.kinds.map((each) => ({ label: locations.titleOf(each.kind), value: each.kind })))

watch(open, (isOpen) => {
  if (!isOpen) return
  const location = props.location
  name.value = location?.title ?? ''
  typedShortName.value = null
  limit.value = location?.maxActiveTransfers ?? null
  errors.value = { settings: {} }
  const first = location?.kind ?? locations.kinds.find((each) => each.kind === 'folder')?.kind ?? locations.kinds[0]?.kind
  // Set anew, the kind's settings show through its watcher; the same kind again shows them here
  if (kind.value === first) showSettings()
  else kind.value = first
})
// Each kind needs settings of its own
watch(kind, () => showSettings())
function showSettings(): void {
  const chosen = locations.kinds.find((each) => each.kind === kind.value)
  const location = props.location
  drafts.value = (chosen?.settings ?? []).map((definition) => {
    // A folder is the server's, not the browser's computer's, unless they're the same, as on the desktop
    const translated =
      kind.value === 'folder' && definition.key === 'path' && !server.info?.localFiles
        ? { ...translateSetting(definition, chosen?.pluginId, `storageKinds.${kind.value}.settings`), description: t('locations.adding.folderOnServer') }
        : translateSetting(definition, chosen?.pluginId, `storageKinds.${kind.value}.settings`)
    if (!location) return draftOf(translated)
    return definition.kind === 'Secret'
      ? draftOf(translated, null, location.secrets.includes(definition.key))
      : draftOf(translated, location.settings[definition.key] ?? null, definition.key in location.settings)
  })
  errors.value.settings = {}
}

// In the desktop app, a folder's path can be picked
const browses = (draft: SettingDraft) => desktop.available && kind.value === 'folder' && draft.definition.key === 'path'
async function browse(draft: SettingDraft): Promise<void> {
  const folder = await desktop.pickFolder(draft.definition.title).catch(() => null)
  if (folder) {
    draft.value = folder.path
    checkSetting(draft)
  }
}

function checkName(): boolean {
  errors.value.name = locationTitleError(name.value, locations.all.filter((each) => each.name !== props.location?.name))
  return !errors.value.name
}
function checkShortName(): boolean {
  if (!typedShortName.value?.trim()) typedShortName.value = null
  else typedShortName.value = typedShortName.value.trim()
  errors.value.shortName = props.location || typedShortName.value === null ? null : shortNameError(typedShortName.value, taken.value)
  return !errors.value.shortName
}
function checkSetting(draft: SettingDraft): boolean {
  errors.value.settings[draft.definition.key] = settingError(draft, otherServer.value)
  return !errors.value.settings[draft.definition.key]
}
// A field that shows what's wrong is checked again as it's typed in, so its error goes as soon as it's right, not on
// leaving it, when the form shifting up under the pointer would make the click that left it miss
watch(name, () => {
  if (errors.value.name) checkName()
})
watch(typedShortName, () => {
  if (errors.value.shortName) checkShortName()
})
watch(
  () => drafts.value.map((draft) => draft.value),
  () => drafts.value.forEach((draft) => errors.value.settings[draft.definition.key] && checkSetting(draft)),
)

// A value the user has to confirm before Naqel signs in there, such as an SSH server's host key, and what goes on then
const confirming = ref<{ draft: SettingDraft; value: string; then: () => Promise<void> } | null>(null)
const confirmation = useTemplateRef<HTMLElement>('confirmation')
function askToConfirm(error: unknown, then: () => Promise<void>): boolean {
  if (!(error instanceof NaqelError) || `server.${error.key}` !== 'server.locations.confirmSetting') return false
  const draft = drafts.value.find((each) => each.definition.key === error.args.setting)
  if (!draft) return false
  confirming.value = { draft, value: error.args.value ?? '', then }
  void nextTick(() => confirmation.value?.scrollIntoView({ block: 'nearest' }))
  return true
}
async function confirm(): Promise<void> {
  const asked = confirming.value
  if (!asked) return
  asked.draft.value = asked.value
  confirming.value = null
  await asked.then()
}
// It was another server's, once anything else is typed
watch(
  () => [open.value, kind.value, ...drafts.value.map((draft) => draft.value)],
  () => (confirming.value = null),
)

// What's typed, tried before it's kept; a secret not typed again is the location's
async function test(): Promise<void> {
  errors.value.form = null
  confirming.value = null
  if (!shown.value.map(checkSetting).every(Boolean) || !kind.value) return
  await testSettings(kind.value, valuesOf(drafts.value), props.location?.name ?? null, (error) => askToConfirm(error, test))
}

async function save(): Promise<void> {
  errors.value.form = null
  confirming.value = null
  const valid = [checkName(), checkShortName(), ...shown.value.map(checkSetting)].every(Boolean)
  if (!valid || !kind.value) return
  saving.value = true
  try {
    if (props.location) {
      const saved = await locations.update(props.location.name, name.value.trim(), valuesOf(drafts.value), limit.value ?? null)
      toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('locations.editing.saved', { name: saved.title }) })
      open.value = false
    } else {
      const added = await locations.add(name.value.trim(), typedShortName.value, kind.value, valuesOf(drafts.value), limit.value ?? null)
      toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('locations.adding.added', { name: added.title }) })
      open.value = false
      emit('added', added)
    }
  } catch (error) {
    if (askToConfirm(error, save)) return
    if (error instanceof NaqelError && error.code === 'AlreadyExists') {
      // Which of the two another has, or Naqel keeps for itself, as the server says it
      if (typedShortName.value && error.args.name === typedShortName.value) errors.value.shortName = t('locations.name.shortTaken')
      else errors.value.name = t('locations.name.taken')
    } else {
      errors.value.form = messageOf(error)
    }
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <AppDialog size="lg" v-model:open="open" :title="location ? t('locations.editing.title', { name: location.title }) : t('locations.adding.title')">
    <template #body>
      <form id="location-form" novalidate data-testid="location-form" @submit.prevent="save">
        <FieldGroup layout="grid">
          <UFormField class="field field--half" :label="t('locations.adding.name')" required :error="errors.name ?? undefined">
            <UInput v-model="name" dir="auto" class="w-full" autocomplete="off" autofocus :placeholder="t('locations.adding.namePlaceholder')" @blur="name && checkName()" />
          </UFormField>
          <UFormField v-if="!location" class="field field--half" :label="t('locations.adding.shortName')" :help="t('locations.adding.shortNameHelp', { link: `location://${shortName}/` })" :error="errors.shortName ?? undefined">
            <UInput v-model="shortName" dir="ltr" class="w-full" autocomplete="off" spellcheck="false" autocapitalize="none" @blur="checkShortName" />
          </UFormField>
          <UFormField v-if="!location && kindChoices.length > 1" class="field" :label="t('locations.adding.kind')">
            <USelect v-model="kind" :items="kindChoices" class="w-full" />
          </UFormField>
          <div v-else-if="location" class="form__kept field field--half">
            <p>{{ t('locations.editing.kind', { kind: locations.titleOf(location.kind) }) }}</p>
            <p>{{ t('locations.editing.shortName', { name: location.name }) }}</p>
          </div>
          <SettingField
            v-for="(draft, index) in shown"
            :key="draft.definition.key"
            v-model="draft.value"
            :draft="draft"
            :other-server="otherServer"
            :error="errors.settings[draft.definition.key]"
            :class="{ 'field--half': !wide[index] }"
            @blur="draft.value && checkSetting(draft)"
          >
            <template v-if="browses(draft)" #beside>
              <AppButton kind="secondary" icon="i-lucide-folder-search" @click="browse(draft)">{{ t('locations.adding.chooseFolder') }}</AppButton>
            </template>
          </SettingField>
          <UFormField class="field" :label="t('locations.limit.label')" :help="t(kind === 'folder' ? 'locations.limit.folderHelp' : 'locations.limit.help')">
            <UInputNumber v-model="limit" :min="0" class="w-full sm:max-w-60" />
          </UFormField>
          <div v-if="confirming" ref="confirmation" class="field" role="alert" data-testid="location-confirm">
            <UAlert
              color="warning"
              variant="subtle"
              icon="i-lucide-shield-question"
              :title="t('locations.confirm.title', { setting: confirming.draft.definition.title })"
              :actions="[{ label: t('locations.confirm.go'), color: 'neutral', variant: 'outline', onClick: confirm }]"
            >
              <template #description>
                <p class="form__value" dir="ltr">{{ confirming.value }}</p>
                <p>{{ t('locations.confirm.about') }}</p>
              </template>
            </UAlert>
          </div>
          <p v-if="errors.form" class="form__error" role="alert">{{ errors.form }}</p>
        </FieldGroup>
      </form>
    </template>
    <template #footer>
      <div class="form__actions">
        <AppButton kind="quiet" icon="i-lucide-plug-zap" class="form__test" :loading="testing" :disabled="!kind" @click="test">
          {{ t('locations.test') }}
        </AppButton>
        <div class="form__end">
          <AppButton kind="secondary" @click="open = false">{{ t('common.cancel') }}</AppButton>
          <AppButton type="submit" form="location-form" :icon="location ? undefined : 'i-lucide-plus'" :loading="saving" :disabled="!kind">
            {{ location ? t('locations.editing.save') : t('locations.adding.add') }}
          </AppButton>
        </div>
      </div>
    </template>
  </AppDialog>
</template>

<style scoped>
.form__kept {
  color: var(--color-text-muted);
}
.form__error {
  color: var(--color-danger);
}
.form__value {
  margin-block-end: var(--space-2);
  overflow-wrap: anywhere;
}
.form__actions {
  display: flex;
  flex-wrap: wrap;
  justify-content: flex-end;
  gap: var(--space-2);
  width: 100%;
}
.form__test {
  margin-inline-end: auto;
}
/* Both on the next line where there's no room for all, never one alone */
.form__end {
  display: flex;
  gap: var(--space-2);
}
</style>
