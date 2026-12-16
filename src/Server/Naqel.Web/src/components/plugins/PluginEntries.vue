<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { computed, ref } from 'vue'
import ConfirmDialog from '../common/ConfirmDialog.vue'
import PluginEntryDialog from './PluginEntryDialog.vue'
import { entrySummary, type EntryKind, type PluginEntry } from '../../lib/plugins'
import { usePlugins } from '../../stores/plugins'
import { translatePlugin } from '../../i18n/plugins'

// A plugin's list of one kind of entry, such as its webhooks, in its settings: each by its name and its first setting,
// such as the URL, to edit or remove, and a button to add one. The settings panel lists them again after each change.
// Parts: part-entries, part-entry.
const props = defineProps<{ pluginId: string; kind: EntryKind; entries: PluginEntry[] }>()
const emit = defineEmits<{ changed: [] }>()
const plugins = usePlugins()
const { t } = useI18n()

const title = computed(() => translatePlugin(props.pluginId, `entryKinds.${props.kind.kind}.title`, props.kind.title))
const description = computed(() =>
  props.kind.description ? translatePlugin(props.pluginId, `entryKinds.${props.kind.kind}.description`, props.kind.description) : null,
)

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
  await plugins.removeEntry(props.pluginId, removing.value!.id)
  emit('changed')
}
</script>

<template>
  <section class="entries part-entries" :aria-label="title" :data-testid="`entries-${kind.kind}`">
    <header class="entries__header">
      <h3 class="entries__title">{{ title }}</h3>
      <p v-if="description" class="entries__description">{{ description }}</p>
    </header>
    <ul v-if="entries.length > 0" class="entries__list">
      <li v-for="entry in entries" :key="entry.id" class="entry part-entry">
        <div class="entry__text">
          <bdi class="entry__name">{{ entry.name }}</bdi>
          <span v-if="entrySummary(kind, entry)" class="entry__summary numeric" dir="ltr">{{ entrySummary(kind, entry) }}</span>
        </div>
        <AppButton kind="quiet" size="sm" icon="i-lucide-pencil" :aria-label="t('plugins.entries.edit', { name: entry.name })" @click="edit(entry)" />
        <AppButton kind="danger-quiet" size="sm" icon="i-lucide-trash-2" :aria-label="t('plugins.entries.remove', { name: entry.name })" @click="askRemove(entry)" />
      </li>
    </ul>
    <p v-else class="entries__none">{{ t('plugins.entries.none') }}</p>
    <AppButton kind="secondary" icon="i-lucide-plus" class="self-start" @click="edit(null)">{{ t('plugins.entries.addTitle', { kind: title }) }}</AppButton>

    <PluginEntryDialog v-model:open="dialogOpen" :plugin-id="pluginId" :kind="kind" :entry="editing" @saved="emit('changed')" />
    <ConfirmDialog
      v-model:open="removeOpen"
      :title="t('plugins.entries.removeTitle', { name: removing?.name })"
      :description="t('plugins.entries.removeDescription')"
      :action="t('plugins.entries.removeAction')"
      danger
      :run="remove"
    />
  </section>
</template>

<style scoped>
.entries {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
}
.entries__title {
  font-family: var(--font-heading);
  font-size: var(--text-base);
}
.entries__description,
.entries__none {
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.entries__list {
  display: flex;
  flex-direction: column;
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-md);
}
.entry {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  padding: var(--space-2) var(--space-3);
}
.entry + .entry {
  border-top: var(--line-thin) solid var(--color-border);
}
.entry__text {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-width: 0;
}
.entry__summary {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
</style>
