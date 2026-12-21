<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useToast } from '@nuxt/ui/composables'
import { computed, ref, watch } from 'vue'
import FieldGroup from '../common/FieldGroup.vue'
import PageSection from '../common/PageSection.vue'
import SettingField from '../settings/SettingField.vue'
import PluginEntries from './PluginEntries.vue'
import { NaqelError } from '../../api/client'
import { settingsSections, type PluginAction, type PluginEntry, type PluginInfo, type SettingGroup } from '../../lib/plugins'
import { changesOf, draftOf, isChanged, savedDraft, settingError, typedValues, type SettingDraft } from '../../lib/settings'
import { usePlugins } from '../../stores/plugins'
import { usePluginAction } from '../../composables/usePluginAction'
import { translatePlugin, translateSetting } from '../../i18n/plugins'

// A loaded plugin's page in Settings (/settings/plugins/<id>): its settings, with their values, to change, in a
// section named after it, and those in a group in a section of the group's; a value cleared returns to the setting's
// default, and a secret is never shown, only whether it's set. Its actions, such as a test notification, are buttons
// in their sections, run with what's typed. Saving sends what changed, all at once, which the plugin checks together,
// at the end of the last section with settings. Below them, a section for each of its lists, such as its webhooks,
// each changed at once. The fields follow a change made elsewhere while nothing is typed in them.
const props = defineProps<{ plugin: PluginInfo }>()
const plugins = usePlugins()
const toast = useToast()
const { t } = useI18n()

const drafts = ref<SettingDraft[]>([])
const entries = ref<PluginEntry[]>([])
const entryKinds = computed(() => props.plugin.entryKinds)
const errors = ref<Record<string, string | null>>({})
const loaded = ref(false)
const saving = ref(false)
const problem = ref<string | null>(null)
const changed = computed(() => drafts.value.filter(isChanged))
const description = computed(() => (props.plugin.description ? translatePlugin(props.plugin.id, 'description', props.plugin.description) : undefined))
const sections = computed(() => settingsSections(props.plugin, drafts.value))
// The section whose end has the buttons to save: the last with settings, or the first
const saveIn = computed(() => sections.value.reduce((last, section, index) => (section.drafts.length > 0 ? index : last), 0))
const empty = computed(() => drafts.value.length === 0 && props.plugin.actions.length === 0 && entryKinds.value.length === 0 && !problem.value)
// The plugin's own section holds nothing where all its settings are in groups, or it has only lists
const holds = (section: (typeof sections.value)[number]) => section.drafts.length > 0 || section.actions.length > 0 || empty.value || problem.value !== null
const actions = usePluginAction()

const groupTitle = (group: SettingGroup) => translatePlugin(props.plugin.id, `settingGroups.${group.key}.title`, group.title)
const groupDescription = (group: SettingGroup) =>
  group.description ? translatePlugin(props.plugin.id, `settingGroups.${group.key}.description`, group.description) : undefined

// The settings as they're kept; what's typed meanwhile stays, unless it's undone
async function load(undo = false): Promise<void> {
  const pluginId = props.plugin.id
  try {
    const [values, listed] = await Promise.all([plugins.settings(pluginId), entryKinds.value.length > 0 ? plugins.entries(pluginId) : []])
    entries.value = listed
    if (!undo && (changed.value.length > 0 || saving.value)) return
    drafts.value = values.map((setting) => draftOf(translateSetting(setting.definition, pluginId, 'settings'), setting.value, setting.isSet))
    errors.value = {}
    problem.value = null
  } catch (error) {
    problem.value = error instanceof NaqelError ? error.message : String(error)
  } finally {
    loaded.value = true
  }
}
// The plugins' event says its settings or entries changed, here or elsewhere
watch(
  () => plugins.all,
  () => {
    if (changed.value.length === 0 && !saving.value) void load()
  },
  { immediate: true },
)

// After an entry changed, its list as the server has it, while what's typed above stays
async function listEntries(): Promise<void> {
  try {
    entries.value = await plugins.entries(props.plugin.id)
  } catch (error) {
    problem.value = error instanceof NaqelError ? error.message : String(error)
  }
}

function check(draft: SettingDraft): boolean {
  errors.value[draft.definition.key] = settingError(draft)
  return !errors.value[draft.definition.key]
}

async function save(): Promise<void> {
  if (!drafts.value.map(check).every(Boolean)) return
  saving.value = true
  problem.value = null
  try {
    const sent = changesOf(drafts.value)
    await plugins.setSettings(props.plugin.id, sent)
    // Kept as sent; anything typed since stays changed
    drafts.value = drafts.value.map((draft) => (draft.definition.key in sent ? savedDraft(draft, sent[draft.definition.key] ?? null) : draft))
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('plugins.pluginSettings.saved', { name: props.plugin.name }) })
  } catch (error) {
    problem.value = error instanceof NaqelError ? error.message : String(error)
  } finally {
    saving.value = false
  }
}

// An action runs with what's typed, saved or not, once it's right
async function run(action: PluginAction): Promise<void> {
  if (!drafts.value.map(check).every(Boolean)) return
  await actions.run(props.plugin.id, action, typedValues(drafts.value))
}
</script>

<template>
  <div data-testid="plugin-settings" :data-plugin="plugin.id">
    <PageSection v-if="!loaded" id="plugin-section" :title="plugin.name" :description="description">
      <div class="settings" aria-busy="true" :aria-label="t('plugins.pluginSettings.loading')">
        <USkeleton v-for="row in 2" :key="row" class="h-14 w-full" />
      </div>
    </PageSection>
    <form v-else novalidate @submit.prevent="save">
      <PageSection
        v-for="(section, index) in sections"
        :id="section.group ? `group-${section.group.key}` : 'plugin-section'"
        :key="section.group?.key ?? ''"
        :title="section.group ? groupTitle(section.group) : plugin.name"
        :description="section.group ? groupDescription(section.group) : description"
        :bare="!section.group && !holds(section)"
      >
        <template v-if="!section.group" #about>
          <p class="settings__about">
            <span class="tabular">{{ plugin.version }}</span><template v-if="plugin.authors"> · {{ t('plugins.by', { authors: plugin.authors }) }}</template>
          </p>
        </template>
        <FieldGroup layout="rows">
          <UEmpty
            v-if="!section.group && empty"
            icon="i-lucide-sliders-horizontal"
            :title="t('plugins.pluginSettings.noneTitle')"
            :description="t('plugins.pluginSettings.noneDescription')"
            variant="naked"
          />
          <SettingField
            v-for="draft in section.drafts"
            :key="draft.definition.key"
            v-model="draft.value"
            :draft="draft"
            :error="errors[draft.definition.key]"
            @blur="check(draft)"
          />
          <div v-for="action in section.actions" :key="action.key" class="settings__action">
            <AppButton kind="secondary" icon="i-lucide-play" :loading="actions.running.value === action.key" @click="run(action)">
              {{ actions.titleOf(plugin.id, action) }}
            </AppButton>
            <p v-if="action.description" class="settings__hint">{{ actions.descriptionOf(plugin.id, action) }}</p>
          </div>
          <template v-if="index === saveIn">
            <p v-if="drafts.length > 0" class="settings__hint">{{ t('plugins.pluginSettings.hint') }}</p>
            <p v-if="problem" class="settings__error" role="alert">{{ problem }}</p>
            <div v-if="drafts.length > 0" class="settings__actions">
              <AppButton v-if="changed.length > 0" kind="quiet" @click="load(true)">{{ t('plugins.pluginSettings.undo') }}</AppButton>
              <AppButton type="submit" :loading="saving" :disabled="changed.length === 0">{{ t('plugins.pluginSettings.save') }}</AppButton>
            </div>
          </template>
        </FieldGroup>
      </PageSection>
      <!-- In the form only so that sections follow each other; their dialogs are forms of their own, elsewhere -->
      <PageSection
        v-for="kind in entryKinds"
        :id="`list-${kind.kind}`"
        :key="kind.kind"
        :title="translatePlugin(plugin.id, `entryKinds.${kind.kind}.title`, kind.title)"
        :description="kind.description ? translatePlugin(plugin.id, `entryKinds.${kind.kind}.description`, kind.description) : undefined"
      >
        <PluginEntries :plugin="plugin" :kind="kind" :entries="entries.filter((entry) => entry.kind === kind.kind)" @changed="listEntries" />
      </PageSection>
    </form>
  </div>
</template>

<style scoped>
.settings {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.settings__about {
  margin-top: var(--space-1);
}
.settings__about,
.settings__hint {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.settings__error {
  color: var(--color-danger);
}
.settings__action {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-3);
}
.settings__actions {
  display: flex;
  justify-content: flex-end;
  gap: var(--space-2);
}
</style>
