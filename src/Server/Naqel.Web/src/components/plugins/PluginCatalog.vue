<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useToast } from '@nuxt/ui/composables'
import { onMounted, ref } from 'vue'
import ItemRow from '../common/ItemRow.vue'
import { NaqelError } from '../../api/client'
import { packageAction, type PluginPackage } from '../../lib/plugins'
import { usePlugins } from '../../stores/plugins'
import { useServer } from '../../stores/server'

// The catalog: searches the plugin sources, and installs or updates what it finds, at once. Searched as it opens when
// it's given something to search for, such as a link's scheme that nothing handles.
const props = defineProps<{ query?: string }>()
const emit = defineEmits<{ installed: [plugin: PluginPackage] }>()
const plugins = usePlugins()
const server = useServer()
const toast = useToast()
const { t } = useI18n()

const query = ref(props.query ?? '')
const searching = ref(false)
const searchError = ref<string | null>(null)
const installing = ref<string | null>(null)
const messageOf = (failure: unknown) => (failure instanceof NaqelError ? failure.message : String(failure))

async function search(): Promise<void> {
  searching.value = true
  searchError.value = null
  try {
    await plugins.search(query.value.trim())
  } catch (failure) {
    searchError.value = messageOf(failure)
  } finally {
    searching.value = false
  }
}
onMounted(() => {
  if (props.query !== undefined) void search()
})

async function install(found: PluginPackage): Promise<void> {
  installing.value = found.id
  try {
    await plugins.install(found.id, found.version)
    await plugins.load()
    const plugin = plugins.all.find((each) => each.id.toLowerCase() === found.id.toLowerCase())
    if (plugin?.status === 'Failed') {
      toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('plugins.install.didntLoad', { title: found.title, version: found.version }), description: plugin.problem ?? undefined })
    } else if (plugin?.status === 'Pending' || plugin?.pendingVersion) {
      toast.add({ color: 'info', icon: 'i-lucide-refresh-cw', title: t(server.access?.desktop ? 'plugins.install.nextNaqel' : 'plugins.install.nextServer', { title: found.title, version: found.version }) })
    } else {
      toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('plugins.install.done', { title: found.title, version: found.version }) })
      emit('installed', found)
    }
  } catch (failure) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('plugins.install.failed', { title: found.title }), description: messageOf(failure) })
  } finally {
    installing.value = null
  }
}
</script>

<template>
  <section class="catalog" :aria-label="t('plugins.catalog')">
    <form class="catalog__search" role="search" @submit.prevent="search">
      <UInput v-model="query" dir="auto" icon="i-lucide-search" :placeholder="t('plugins.search.placeholder')" :aria-label="t('plugins.search.label')" class="flex-1" />
      <AppButton kind="secondary" type="submit" :loading="searching">{{ t('plugins.search.submit') }}</AppButton>
    </form>
    <UAlert v-if="searchError" color="error" variant="subtle" icon="i-lucide-circle-x" :title="t('plugins.search.failed')" :description="searchError" class="m-4" />
    <UEmpty
      v-else-if="plugins.found === null"
      icon="i-lucide-search"
      :title="t('plugins.search.startTitle')"
      :description="t('plugins.search.startDescription')"
      variant="naked"
      class="py-10"
    />
    <UEmpty
      v-else-if="plugins.found.length === 0"
      icon="i-lucide-search-x"
      :title="t('plugins.search.noneTitle')"
      :description="query ? t('plugins.search.noneMatches', { query }) : t('plugins.search.noneAtAll')"
      variant="naked"
      class="py-10"
    />
    <ul v-else class="catalog__rows" data-testid="catalog">
      <ItemRow v-for="found in plugins.found" :key="`${found.source}/${found.id}`" icon="i-lucide-package" :title="found.title" :data-package="found.id">
        <template #badges>
          <span class="tabular version">{{ found.version }}</span>
          <UBadge v-if="!found.compatible" color="neutral" variant="soft" class="rounded-full">{{ t('plugins.found.notForThisVersion') }}</UBadge>
        </template>
        <span v-if="found.description">{{ found.description }}</span>
        <span
          >{{ found.authors ? t('plugins.found.idBy', { id: found.id, authors: found.authors }) : found.id }} · {{ t('plugins.found.from') }}
          <span class="numeric">{{ found.source }}</span></span
        >
        <template #actions>
          <AppButton
            :kind="packageAction(found, plugins.all).enabled ? 'primary' : 'quiet'"
            :disabled="!packageAction(found, plugins.all).enabled"
            :loading="installing === found.id"
            :aria-label="t('plugins.found.action', { action: packageAction(found, plugins.all).label, title: found.title })"
            @click="install(found)"
          >
            {{ packageAction(found, plugins.all).label }}
          </AppButton>
        </template>
      </ItemRow>
    </ul>
  </section>
</template>

<style scoped>
.catalog {
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-lg);
  background: var(--color-surface-raised);
  overflow: hidden;
}
.catalog__search {
  display: flex;
  gap: var(--space-2);
  padding: var(--space-3) var(--space-4);
  border-bottom: var(--line-thin) solid var(--color-border);
  background: var(--color-surface-page);
}
.catalog__rows {
  margin: 0;
  padding: 0;
  list-style: none;
}
.version {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
</style>
