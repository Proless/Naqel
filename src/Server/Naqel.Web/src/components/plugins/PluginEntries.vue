<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { computed, ref } from 'vue'
import ConfirmDialog from '../common/ConfirmDialog.vue'
import PageSheet from '../common/PageSheet.vue'
import SmallRow from '../common/SmallRow.vue'
import PluginEntryDialog from './PluginEntryDialog.vue'
import { entrySummary, type EntryKind, type PluginEntry, type PluginInfo } from '../../lib/plugins'
import { usePlugins } from '../../stores/plugins'
import { translatePlugin, translateSetting } from '../../i18n/plugins'

// A plugin's list of one kind of entry, such as its webhooks, on a sheet of its settings page: each by its name and its
// first setting, such as the URL, to edit or remove, and a button to add one. The page lists them again after each change.
const props = defineProps<{ plugin: PluginInfo; kind: EntryKind; entries: PluginEntry[] }>()
const pluginId = computed(() => props.plugin.id)
const emit = defineEmits<{ changed: [] }>()
const plugins = usePlugins()
const { t } = useI18n()

const title = computed(() => translatePlugin(pluginId.value, `entryKinds.${props.kind.kind}.title`, props.kind.title))
const description = computed(() => (props.kind.description ? translatePlugin(pluginId.value, `entryKinds.${props.kind.kind}.description`, props.kind.description) : undefined))
// Its settings in the plugin's words, for what an entry shows of them
const worded = computed(() => ({ ...props.kind, settings: props.kind.settings.map((setting) => translateSetting(setting, pluginId.value, `entryKinds.${props.kind.kind}.settings`)) }))

const editing = ref<PluginEntry | null>(null)
const dialogOpen = ref(false)
function edit(entry: PluginEntry | null): void {
  editing.value = entry
  dialogOpen.value = true
}

const removing = ref<PluginEntry | null>(null)
const removeOpen = ref(false)
function askRemove(entry: PluginEntry): void {
  removing.value = entry
  removeOpen.value = true
}
async function remove(): Promise<void> {
  await plugins.removeEntry(pluginId.value, removing.value!.id)
  emit('changed')
}
</script>

<template>
  <PageSheet :id="`entries-${kind.kind}`" :title="title" :description="description">
    <template #actions>
      <AppButton kind="secondary" icon="i-lucide-plus" @click="edit(null)">{{ t('plugins.entries.addTitle', { kind: title }) }}</AppButton>
    </template>
    <ul v-if="entries.length > 0">
      <SmallRow v-for="entry in entries" :key="entry.id" :title="entry.name">
        <bdi v-if="entrySummary(worded, entry)">{{ entrySummary(worded, entry) }}</bdi>
        <template #actions>
          <AppButton kind="quiet" icon="i-lucide-pencil" :aria-label="t('plugins.entries.edit', { name: entry.name })" @click="edit(entry)" />
          <AppButton kind="quiet" icon="i-lucide-trash-2" :aria-label="t('plugins.entries.remove', { name: entry.name })" @click="askRemove(entry)" />
        </template>
      </SmallRow>
    </ul>
    <p v-else class="none">{{ t('plugins.entries.none') }}</p>

    <PluginEntryDialog v-model:open="dialogOpen" :plugin="plugin" :kind="kind" :entry="editing" @saved="emit('changed')" />
    <ConfirmDialog
      v-model:open="removeOpen"
      :title="t('plugins.entries.removeTitle', { name: removing?.name })"
      :description="t('plugins.entries.removeDescription')"
      :action="t('plugins.entries.removeAction')"
      danger
      :run="remove"
    />
  </PageSheet>
</template>

<style scoped>
.none {
  padding: var(--space-4);
  color: var(--color-text-muted);
}
</style>
