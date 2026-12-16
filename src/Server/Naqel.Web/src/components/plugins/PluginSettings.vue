<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useToast } from '@nuxt/ui/composables'
import { computed, ref, watch } from 'vue'
import PageSection from '../common/PageSection.vue'
import SettingField from '../settings/SettingField.vue'
import PluginEntries from './PluginEntries.vue'
import { NaqelError } from '../../api/client'
import type { PluginEntry, PluginInfo } from '../../lib/plugins'
import { draftOf, isChanged, resultOf, settingError, type SettingDraft } from '../../lib/settings'
import { usePlugins } from '../../stores/plugins'
import { translatePlugin, translateSetting } from '../../i18n/plugins'

// A loaded plugin's page in Settings (/settings/plugins/<id>): its settings, with their values, to change, in a
// section named after it; a value cleared returns to the setting's default, and a secret is never shown, only whether
// it's set. Saving sends only what changed. Below them, a section for each of its lists, such as its webhooks, each
// changed at once. The fields follow a change made elsewhere while nothing is typed in them.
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

async function load(): Promise<void> {
  const pluginId = props.plugin.id
  try {
    const [values, listed] = await Promise.all([plugins.settings(pluginId), entryKinds.value.length > 0 ? plugins.entries(pluginId) : []])
    entries.value = listed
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
    for (const draft of changed.value) {
      await plugins.setSetting(props.plugin.id, draft.definition.key, resultOf(draft))
    }
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('plugins.pluginSettings.saved', { name: props.plugin.name }) })
    await load()
  } catch (error) {
    problem.value = error instanceof NaqelError ? error.message : String(error)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <div data-testid="plugin-settings" :data-plugin="plugin.id">
    <PageSection id="plugin-section" :title="plugin.name" :description="description">
      <div v-if="!loaded" class="settings" aria-busy="true" :aria-label="t('plugins.pluginSettings.loading')">
        <USkeleton v-for="row in 2" :key="row" class="h-14 w-full" />
      </div>
      <form v-else class="settings" novalidate @submit.prevent="save">
        <p class="settings__about">
          <span class="tabular">{{ plugin.version }}</span><template v-if="plugin.authors"> · {{ t('plugins.by', { authors: plugin.authors }) }}</template>
        </p>
        <UEmpty v-if="drafts.length === 0 && entryKinds.length === 0 && !problem" icon="i-lucide-sliders-horizontal" :title="t('plugins.pluginSettings.noneTitle')" :description="t('plugins.pluginSettings.noneDescription')" variant="naked" />
        <SettingField
          v-for="draft in drafts"
          :key="draft.definition.key"
          v-model="draft.value"
          :draft="draft"
          :error="errors[draft.definition.key]"
          @blur="check(draft)"
        />
        <p v-if="drafts.length > 0" class="settings__hint">{{ t('plugins.pluginSettings.hint') }}</p>
        <p v-if="problem" class="settings__error" role="alert">{{ problem }}</p>
        <div v-if="drafts.length > 0" class="settings__actions">
          <AppButton v-if="changed.length > 0" kind="quiet" @click="load">{{ t('plugins.pluginSettings.undo') }}</AppButton>
          <AppButton type="submit" :loading="saving" :disabled="changed.length === 0">{{ t('plugins.pluginSettings.save') }}</AppButton>
        </div>
      </form>
    </PageSection>
    <template v-if="loaded">
      <PageSection
        v-for="kind in entryKinds"
        :id="`list-${kind.kind}`"
        :key="kind.kind"
        :title="translatePlugin(plugin.id, `entryKinds.${kind.kind}.title`, kind.title)"
        :description="kind.description ? translatePlugin(plugin.id, `entryKinds.${kind.kind}.description`, kind.description) : undefined"
      >
        <PluginEntries :plugin-id="plugin.id" :kind="kind" :entries="entries.filter((entry) => entry.kind === kind.kind)" @changed="listEntries" />
      </PageSection>
    </template>
  </div>
</template>

<style scoped>
.settings {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.settings__about,
.settings__hint {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.settings__error {
  color: var(--color-danger);
}
.settings__actions {
  display: flex;
  justify-content: flex-end;
  gap: var(--space-2);
}
</style>
