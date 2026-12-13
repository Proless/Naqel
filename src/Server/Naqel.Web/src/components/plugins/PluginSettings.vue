<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useLanguage } from '../../composables/useLanguage'
import { useToast } from '@nuxt/ui/composables'
import { computed, ref, watch } from 'vue'
import SettingField from '../settings/SettingField.vue'
import { NaqelError } from '../../api/client'
import type { PluginInfo } from '../../lib/plugins'
import { draftOf, isChanged, resultOf, settingError, type SettingDraft } from '../../lib/settings'
import { usePlugins } from '../../stores/plugins'
import { translatePlugin, translateSetting } from '../../i18n/plugins'

// A loaded plugin's settings, with their values, to change; a value cleared returns to the setting's default, and a
// secret is never shown, only whether it's set. Saving sends only what changed.
const open = defineModel<boolean>('open', { default: false })
const props = defineProps<{ plugin: PluginInfo | null }>()
const plugins = usePlugins()
const toast = useToast()
const { t } = useI18n()
const { dir } = useLanguage()

const drafts = ref<SettingDraft[]>([])
const errors = ref<Record<string, string | null>>({})
const loading = ref(false)
const saving = ref(false)
const problem = ref<string | null>(null)
const changed = computed(() => drafts.value.filter(isChanged))

async function load(): Promise<void> {
  if (!props.plugin) return
  loading.value = true
  problem.value = null
  errors.value = {}
  try {
    const values = await plugins.settings(props.plugin.id)
    const pluginId = props.plugin.id
    drafts.value = values.map((setting) => draftOf(translateSetting(setting.definition, pluginId, 'settings'), setting.value, setting.isSet))
  } catch (error) {
    drafts.value = []
    problem.value = error instanceof NaqelError ? error.message : String(error)
  } finally {
    loading.value = false
  }
}
watch([open, () => props.plugin?.id], () => open.value && void load(), { immediate: true })

function check(draft: SettingDraft): boolean {
  errors.value[draft.definition.key] = settingError(draft)
  return !errors.value[draft.definition.key]
}

async function save(): Promise<void> {
  if (!props.plugin || !drafts.value.map(check).every(Boolean)) return
  saving.value = true
  problem.value = null
  try {
    for (const draft of changed.value) {
      await plugins.setSetting(props.plugin.id, draft.definition.key, resultOf(draft))
    }
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('plugins.settingsPanel.saved', { name: props.plugin.name }) })
    await load()
  } catch (error) {
    problem.value = error instanceof NaqelError ? error.message : String(error)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <USlideover v-model:open="open" :title="plugin ? t('plugins.settingsPanel.title', { name: plugin.name }) : ''" :description="plugin?.description ? translatePlugin(plugin.id, 'description', plugin.description) : undefined" :side="dir === 'rtl' ? 'left' : 'right'" :ui="{ content: 'sm:max-w-lg' }">
    <template #body>
      <div v-if="loading" class="settings" aria-busy="true" :aria-label="t('plugins.settingsPanel.loading')">
        <USkeleton v-for="row in 2" :key="row" class="h-14 w-full" />
      </div>
      <form v-else id="plugin-settings" class="settings" novalidate data-testid="plugin-settings" @submit.prevent="save">
        <UEmpty v-if="drafts.length === 0 && !problem" icon="i-lucide-sliders-horizontal" :title="t('plugins.settingsPanel.noneTitle')" :description="t('plugins.settingsPanel.noneDescription')" variant="naked" />
        <SettingField
          v-for="draft in drafts"
          :key="draft.definition.key"
          v-model="draft.value"
          :draft="draft"
          :error="errors[draft.definition.key]"
          @blur="check(draft)"
        />
        <p v-if="drafts.length > 0" class="settings__hint">{{ t('plugins.settingsPanel.hint') }}</p>
        <p v-if="problem" class="settings__error" role="alert">{{ problem }}</p>
      </form>
    </template>
    <template #footer>
      <div class="settings__actions">
        <AppButton kind="secondary" @click="open = false">{{ t('plugins.settingsPanel.close') }}</AppButton>
        <AppButton type="submit" form="plugin-settings" :loading="saving" :disabled="changed.length === 0">{{ t('plugins.settingsPanel.save') }}</AppButton>
      </div>
    </template>
  </USlideover>
</template>

<style scoped>
.settings {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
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
  width: 100%;
}
</style>
