<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { computed, onMounted, ref } from 'vue'
import ItemRow from '../common/ItemRow.vue'
import ListGroup from '../common/ListGroup.vue'
import { usePluginInstall } from '../../composables/usePluginInstall'
import { byCategory, packageAction, type PluginPackage } from '../../lib/plugins'
import { messageOf } from '../../lib/errors'
import { usePlugins } from '../../stores/plugins'

// The catalog: searches the plugin sources, and installs or updates what it finds, by category, at once. Searched as it opens,
// for what it's given, such as a link's scheme that nothing handles, or for everything.
const props = defineProps<{ query?: string }>()
const emit = defineEmits<{ installed: [plugin: PluginPackage] }>()
const plugins = usePlugins()
const { t } = useI18n()
const { installing, install: installPackage } = usePluginInstall()

const groups = computed(() => byCategory(plugins.found ?? []))

const query = ref(props.query ?? '')
const searching = ref(false)
const searchError = ref<string | null>(null)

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
  void search()
  void plugins.loadSources().catch(() => undefined)
})

async function install(found: PluginPackage): Promise<void> {
  if (await installPackage(found)) emit('installed', found)
}
</script>

<template>
  <section class="catalog" :aria-label="t('plugins.catalog')">
    <form class="catalog__search" role="search" @submit.prevent="search">
      <UInput v-model="query" dir="auto" icon="i-lucide-search" :placeholder="t('plugins.search.placeholder')" :aria-label="t('plugins.search.label')" class="flex-1" />
      <AppButton kind="secondary" type="submit" :loading="searching">{{ t('plugins.search.submit') }}</AppButton>
    </form>
    <UAlert v-if="searchError" color="error" variant="subtle" icon="i-lucide-circle-x" :title="t('plugins.search.failed')" :description="searchError" class="m-4" />
    <div v-else-if="plugins.found === null" class="catalog__loading" :aria-label="t('plugins.search.searching')" aria-busy="true">
      <USkeleton v-for="row in 2" :key="row" class="h-14 w-full" />
    </div>
    <UEmpty
      v-else-if="plugins.found.length === 0"
      icon="i-lucide-search-x"
      :title="t('plugins.search.noneTitle')"
      :description="query ? t('plugins.search.noneMatches', { query }) : t('plugins.search.noneAtAll')"
      variant="naked"
      class="py-10"
    />
    <ul v-else class="catalog__rows" data-testid="catalog">
      <ListGroup v-for="group in groups" :key="group.category" :title="group.title" :data-category="group.category">
        <ItemRow v-for="found in group.plugins" :key="`${found.source}/${found.id}`" icon="i-lucide-package" :title="found.title" :data-package="found.id">
          <template #badges>
            <span class="tabular version">{{ found.version }}</span>
            <UBadge v-if="!found.compatible" color="neutral" variant="soft" class="rounded-full">{{ t('plugins.found.notForThisVersion') }}</UBadge>
          </template>
          <span v-if="found.description">{{ found.description }}</span>
          <span
            >{{ found.authors ? t('plugins.found.idBy', { id: found.id, authors: found.authors }) : found.id }} · {{ t('plugins.found.from') }}
            <span>{{ plugins.sourceName(found.source) }}</span></span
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
      </ListGroup>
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
.catalog__loading {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  padding: var(--space-4);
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
