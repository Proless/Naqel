<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useToast } from '@nuxt/ui/composables'
import { computed, ref, watch } from 'vue'
import SettingField from '../settings/SettingField.vue'
import { NaqelError } from '../../api/client'
import { locationNameError, writeModes, type LocationInfo, type WriteMode } from '../../lib/locations'
import { draftOf, settingError, shownDrafts, valuesOf, type SettingDraft } from '../../lib/settings'
import { useDesktop } from '../../stores/desktop'
import { useLocations } from '../../stores/locations'
import { useServer } from '../../stores/server'
import { translateSetting } from '../../i18n/plugins'

// Adds a storage location: a name, the kind of storage with the settings it needs, such as a folder's path, and what
// happens when a file is already there. Checked on leaving a field and on adding, then by the server. It opens from
// Locations, and from wherever a location is chosen, which goes on with the one added.
const open = defineModel<boolean>('open', { default: false })
const emit = defineEmits<{ added: [location: LocationInfo] }>()
const locations = useLocations()
const server = useServer()
const desktop = useDesktop()
const toast = useToast()
const { t } = useI18n()

const name = ref('')
const kind = ref<string | undefined>()
const mode = ref<WriteMode>('Overwrite')
const drafts = ref<SettingDraft[]>([])
const errors = ref<{ name?: string | null; settings: Record<string, string | null>; form?: string | null }>({ settings: {} })
const adding = ref(false)

// The settings that apply with what's typed
const shown = computed(() => shownDrafts(drafts.value))

const kindChoices = computed(() => locations.kinds.map((each) => ({ label: locations.titleOf(each.kind), value: each.kind })))

watch(open, (isOpen) => {
  if (!isOpen) return
  name.value = ''
  mode.value = 'Overwrite'
  errors.value = { settings: {} }
  kind.value = locations.kinds.find((each) => each.kind === 'folder')?.kind ?? locations.kinds[0]?.kind
  showSettings()
})
// Each kind needs settings of its own
watch(kind, () => showSettings())
function showSettings(): void {
  const chosen = locations.kinds.find((each) => each.kind === kind.value)
  drafts.value = (chosen?.settings ?? []).map((definition) =>
    // A folder is the server's, not the browser's computer's, unless they're the same, as on the desktop
    draftOf(
      kind.value === 'folder' && definition.key === 'path' && !server.info?.localFiles
        ? { ...translateSetting(definition, chosen?.pluginId, `storageKinds.${kind.value}.settings`), description: t('locations.adding.folderOnServer') }
        : translateSetting(definition, chosen?.pluginId, `storageKinds.${kind.value}.settings`),
    ),
  )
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
  errors.value.name = locationNameError(name.value.trim(), locations.all)
  return !errors.value.name
}
function checkSetting(draft: SettingDraft): boolean {
  errors.value.settings[draft.definition.key] = settingError(draft)
  return !errors.value.settings[draft.definition.key]
}
// A field that shows what's wrong is checked again as it's typed in, so its error goes as soon as it's right, not on
// leaving it, when the form shifting up under the pointer would make the click that left it miss
watch(name, () => {
  if (errors.value.name) checkName()
})
watch(
  () => drafts.value.map((draft) => draft.value),
  () => drafts.value.forEach((draft) => errors.value.settings[draft.definition.key] && checkSetting(draft)),
)

async function add(): Promise<void> {
  errors.value.form = null
  const valid = [checkName(), ...shown.value.map(checkSetting)].every(Boolean)
  if (!valid || !kind.value) return
  adding.value = true
  try {
    const added = await locations.add(name.value.trim(), kind.value, mode.value, valuesOf(drafts.value))
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('locations.adding.added', { name: added.name }) })
    open.value = false
    emit('added', added)
  } catch (error) {
    if (error instanceof NaqelError && error.code === 'AlreadyExists') {
      errors.value.name = t('locations.name.taken')
    } else {
      errors.value.form = error instanceof NaqelError ? error.message : String(error)
    }
  } finally {
    adding.value = false
  }
}
</script>

<template>
  <AppDialog size="lg" v-model:open="open" :title="t('locations.adding.title')">
    <template #body>
      <form id="add-location" class="form" novalidate @submit.prevent="add">
        <UFormField :label="t('locations.adding.name')" required :help="t('locations.adding.nameHelp')" :error="errors.name ?? undefined">
          <UInput v-model="name" dir="auto" class="w-full" autocomplete="off" autofocus placeholder="downloads" @blur="name && checkName()" />
        </UFormField>
        <UFormField v-if="kindChoices.length > 1" :label="t('locations.adding.kind')">
          <USelect v-model="kind" :items="kindChoices" class="w-full" />
        </UFormField>
        <template v-for="draft in shown" :key="draft.definition.key">
          <SettingField v-model="draft.value" :draft="draft" :error="errors.settings[draft.definition.key]" @blur="draft.value && checkSetting(draft)" />
          <AppButton kind="secondary" v-if="browses(draft)" icon="i-lucide-folder-search" class="self-start -mt-2" @click="browse(draft)">{{ t('locations.adding.chooseFolder') }}</AppButton>
        </template>
        <URadioGroup v-model="mode" :items="writeModes" :legend="t('locations.adding.whenThere')" />
        <p v-if="errors.form" class="form__error" role="alert">{{ errors.form }}</p>
      </form>
    </template>
    <template #footer>
      <div class="form__actions">
        <AppButton kind="secondary" @click="open = false">{{ t('common.cancel') }}</AppButton>
        <AppButton type="submit" form="add-location" icon="i-lucide-plus" :loading="adding" :disabled="!kind">{{ t('locations.adding.add') }}</AppButton>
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
.form__actions {
  display: flex;
  justify-content: flex-end;
  gap: var(--space-2);
  width: 100%;
}
</style>
