<script setup lang="ts">
import FieldGroup from '../common/FieldGroup.vue'
import { useI18n } from 'vue-i18n'
import { useToast } from '@nuxt/ui/composables'
import { computed, ref, watch } from 'vue'
import SettingField from '../settings/SettingField.vue'
import { entryActions, type EntryKind, type PluginAction, type PluginEntry, type PluginInfo } from '../../lib/plugins'
import { wideFields } from '../../lib/field-layout'
import { draftOf, serverChanged, settingError, shownDrafts, valuesOf, type SettingDraft } from '../../lib/settings'
import { messageOf } from '../../lib/errors'
import { usePlugins } from '../../stores/plugins'
import { usePluginAction } from '../../composables/usePluginAction'
import { translatePlugin, translateSetting } from '../../i18n/plugins'

// Adds an entry to a plugin's list, such as a webhook, or changes one: a name and the kind's settings, those that apply
// with what's chosen, such as a token only for a bearer token. A secret is never shown; left empty, it's kept.
// Checked on leaving a field and on saving, then by the server and the plugin. The kind's actions, such as a webhook's
// test, run with what's typed, the entry's secrets where none is typed.
const open = defineModel<boolean>('open', { default: false })
const props = defineProps<{ plugin: PluginInfo; kind: EntryKind; entry: PluginEntry | null }>()
const emit = defineEmits<{ saved: [entry: PluginEntry] }>()
const plugins = usePlugins()
const toast = useToast()
const { t } = useI18n()

const name = ref('')
const drafts = ref<SettingDraft[]>([])
const errors = ref<{ name?: string | null; settings: Record<string, string | null>; form?: string | null }>({ settings: {} })
const saving = ref(false)
const shown = computed(() => shownDrafts(drafts.value))
const otherServer = computed(() => serverChanged(drafts.value))
// Which fields take the whole width, the name first among them
const wide = computed(() => wideFields([{ kind: 'Text' }, ...shown.value.map((draft) => draft.definition)]))
const pluginId = computed(() => props.plugin.id)
const kindActions = computed(() => entryActions(props.plugin, props.kind.kind))
const actions = usePluginAction()
const kindTitle = computed(() => translatePlugin(pluginId.value, `entryKinds.${props.kind.kind}.title`, props.kind.title))

watch(open, (isOpen) => {
  if (!isOpen) return
  const entry = props.entry
  name.value = entry?.name ?? ''
  errors.value = { settings: {} }
  drafts.value = props.kind.settings.map((definition) => {
    const translated = translateSetting(definition, pluginId.value, `entryKinds.${props.kind.kind}.settings`)
    if (!entry) return draftOf(translated)
    return definition.kind === 'Secret'
      ? draftOf(translated, null, entry.secrets.includes(definition.key))
      : draftOf(translated, entry.settings[definition.key] ?? null, definition.key in entry.settings)
  })
})

function checkName(): boolean {
  errors.value.name = name.value.trim() ? null : t('plugins.entries.nameNeeded')
  return !errors.value.name
}
function checkSetting(draft: SettingDraft): boolean {
  errors.value.settings[draft.definition.key] = settingError(draft, otherServer.value)
  return !errors.value.settings[draft.definition.key]
}
// An error goes as soon as what's typed is right, as in the other forms
watch(name, () => {
  if (errors.value.name) checkName()
})
watch(
  () => drafts.value.map((draft) => draft.value),
  () => shown.value.forEach((draft) => errors.value.settings[draft.definition.key] && checkSetting(draft)),
)

async function save(): Promise<void> {
  errors.value.form = null
  const valid = [checkName(), ...shown.value.map(checkSetting)].every(Boolean)
  if (!valid) return
  saving.value = true
  try {
    const saved = props.entry
      ? await plugins.updateEntry(pluginId.value, props.entry.id, name.value.trim(), valuesOf(drafts.value))
      : await plugins.addEntry(pluginId.value, props.kind.kind, name.value.trim(), valuesOf(drafts.value))
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t(props.entry ? 'plugins.entries.saved' : 'plugins.entries.added', { name: saved.name }) })
    open.value = false
    emit('saved', saved)
  } catch (error) {
    errors.value.form = messageOf(error)
  } finally {
    saving.value = false
  }
}

async function run(action: PluginAction): Promise<void> {
  errors.value.form = null
  if (!shown.value.map(checkSetting).every(Boolean)) return
  await actions.run(pluginId.value, action, valuesOf(drafts.value), props.entry?.id ?? null)
}
</script>

<template>
  <AppDialog
    size="lg"
    v-model:open="open"
    :title="entry ? t('plugins.entries.editTitle', { name: entry.name }) : t('plugins.entries.addTitle', { kind: kindTitle })"
  >
    <template #body>
      <form id="plugin-entry" novalidate data-testid="plugin-entry" @submit.prevent="save">
        <FieldGroup layout="grid">
          <UFormField class="field" :class="{ 'field--half': !wide[0] }" :label="t('plugins.entries.name')" required :help="t('plugins.entries.nameHelp')" :error="errors.name ?? undefined">
            <UInput v-model="name" dir="auto" class="w-full" autocomplete="off" autofocus @blur="name && checkName()" />
          </UFormField>
          <SettingField
            v-for="(draft, index) in shown"
            :key="draft.definition.key"
            v-model="draft.value"
            :draft="draft"
            :other-server="otherServer"
            :error="errors.settings[draft.definition.key]"
            :class="{ 'field--half': !wide[index + 1] }"
            @blur="draft.value && checkSetting(draft)"
          />
          <p v-if="errors.form" class="form__error" role="alert">{{ errors.form }}</p>
        </FieldGroup>
      </form>
    </template>
    <template #footer>
      <div class="form__actions">
        <AppButton
          v-for="action in kindActions"
          :key="action.key"
          kind="quiet"
          icon="i-lucide-play"
          class="form__run"
          :loading="actions.running.value === action.key"
          @click="run(action)"
        >
          {{ actions.titleOf(pluginId, action) }}
        </AppButton>
        <div class="form__end">
          <AppButton kind="secondary" @click="open = false">{{ t('common.cancel') }}</AppButton>
          <AppButton type="submit" form="plugin-entry" :icon="entry ? undefined : 'i-lucide-plus'" :loading="saving">
            {{ entry ? t('plugins.entries.save') : t('plugins.entries.add') }}
          </AppButton>
        </div>
      </div>
    </template>
  </AppDialog>
</template>

<style scoped>
.form__error {
  color: var(--color-danger);
}
.form__actions {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: flex-end;
  gap: var(--space-2);
  width: 100%;
}
.form__run {
  margin-inline-end: auto;
}
/* Both on the next line where there's no room for all, never one alone */
.form__end {
  display: flex;
  gap: var(--space-2);
}
</style>
