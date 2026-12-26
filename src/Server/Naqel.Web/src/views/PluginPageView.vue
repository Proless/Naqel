<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'
import FieldGroup from '../components/common/FieldGroup.vue'
import PageHeader from '../components/layout/PageHeader.vue'
import SettingField from '../components/settings/SettingField.vue'
import NewTransfer from '../components/transfers/NewTransfer.vue'
import PluginBlocks from '../components/views/PluginBlocks.vue'
import { usePluginPage } from '../composables/usePluginPage'
import { wideFields } from '../lib/field-layout'
import { pagePrefix } from '../lib/pages'
import { shownDrafts } from '../lib/settings'
import { blocksOf, defaultAction, interactiveBlocks } from '../lib/views'
import { useNewTransfer } from '../stores/new-transfer'
import { usePlugins } from '../stores/plugins'

// A plugin's page, such as yt-dlp's search: its title and what it's for, and below them on a sheet the view its plugin
// answers, drawn as data as a link's is in New: its fields, two beside each other where there are several, in which

const route = useRoute()
const plugins = usePlugins()
const { t } = useI18n()

const key = computed(() => String(route.params.page ?? ''))
const entry = computed(() => plugins.pages.find((page) => page.plugin === route.params.plugin && page.key === key.value))
// Which plugin the address names is known once they're listed; one that isn't among them, the server says isn't there
const pluginId = computed(() => entry.value?.pluginId ?? (plugins.loaded ? String(route.params.plugin ?? '') : ''))
const title = computed(() => entry.value?.title ?? '')
const { view, drafts, chosen, failed, loading, pressing, links, show, press, choose, type } = usePluginPage(
  pluginId,
  key,
  computed(() => entry.value?.live ?? false),
)

const fields = computed(() => shownDrafts(drafts.value))
const wide = computed(() => wideFields(fields.value.map((draft) => draft.definition)))

// Enter in a field, not in a list that opens, presses the first primary button
function enter(event: KeyboardEvent): void {
  const target = event.target
  if (!(target instanceof HTMLInputElement) || ['checkbox', 'radio', 'button', 'submit'].includes(target.type) || event.isComposing) return
  const action = defaultAction(view.value)
  if (!action) return
  event.preventDefault()
  void press(action)
}

// New shows here once this page handed over links, not for what was started elsewhere
const draft = useNewTransfer()
const handed = ref(false)
watch(links, (now) => {
  if (now.length === 0) return
  handed.value = true
  draft.start(now.join('\n'))
})
watch(() => draft.open, (isOpen) => !isOpen && (handed.value = false))
</script>

<template>
  <div class="page" :data-page="`${pluginId}/${key}`">
    <PageHeader :title="title" :subtitle="entry?.description ?? undefined" />
    <NewTransfer v-if="handed" />
    <section class="plugin-page" data-testid="plugin-page" :aria-label="title" :aria-busy="loading || pressing !== null">
      <div v-if="loading && !view" class="plugin-page__loading">
        <span class="sr-only" role="status">{{ t('common.loading', { what: title }) }}</span>
        <USkeleton class="h-9 w-full" />
        <USkeleton class="h-3 w-2/3" />
        <USkeleton class="h-3 w-1/2" />
      </div>
      <div v-else-if="failed && !view" class="plugin-page__error">
        <p role="alert">{{ failed }}</p>
        <AppButton kind="secondary" @click="show">{{ t('common.tryAgain') }}</AppButton>
      </div>
      <form v-else-if="view" class="plugin-page__view" novalidate @submit.prevent @keydown.enter="enter">
        <PluginBlocks :blocks="blocksOf(view, interactiveBlocks)" :plugin-id="pluginId" :chosen="chosen" :prefix="pagePrefix(key)" :pressing="pressing" @choose="choose" @press="press">
          <template #fields>
            <FieldGroup v-if="fields.length > 0" layout="grid">
              <SettingField
                v-for="(draft, index) in fields"
                :key="draft.definition.key"
                :model-value="draft.value"
                :draft="draft"
                :class="{ 'field--half': fields.length > 1 && !wide[index] }"
                :data-setting="draft.definition.key"
                @update:model-value="type(draft, $event)"
              />
            </FieldGroup>
          </template>
        </PluginBlocks>
      </form>
    </section>
  </div>
</template>

<style scoped>
.plugin-page {
  padding: var(--space-5);
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-lg);
  background: var(--color-surface-raised);
  box-shadow: var(--shadow-md);
}
.plugin-page__loading {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
}
.plugin-page__error {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-3);
  color: var(--color-danger);
  font-size: var(--text-sm);
}
@media (max-width: 639px) {
  .plugin-page {
    padding: var(--space-4);
  }
}
</style>
