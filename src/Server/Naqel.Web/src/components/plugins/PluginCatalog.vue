<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { computed, onMounted, ref } from 'vue'
import ItemRow from '../common/ItemRow.vue'
import ListGroup from '../common/ListGroup.vue'
import PluginPublisherDialog from './PluginPublisherDialog.vue'
import { usePluginInstall } from '../../composables/usePluginInstall'
import { byCategory, packageAction, usesOf, type PluginPackage } from '../../lib/plugins'
import { messageOf } from '../../lib/errors'
import { usePlugins } from '../../stores/plugins'

// The catalog: searches the plugin sources, and installs or updates what it finds, by category, at once. Searched as it opens,
// for what it's given, such as a link's scheme that nothing handles, or for everything.
// With `own`, it also installs one the user has as a file or a folder.
const props = defineProps<{ query?: string; own?: boolean }>()
const emit = defineEmits<{ installed: [plugin: PluginPackage] }>()
const plugins = usePlugins()
const { t } = useI18n()
const { installing, install: installPackage, installingFile, installOwn, asking, answer } = usePluginInstall()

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

// Who nuget.org says owns it, where it does, rather than who the package says made it
const madeBy = (found: PluginPackage) => found.owners.join(', ') || found.authors
const licenceOf = (found: PluginPackage) => (found.license ? t('plugins.found.licenceOf', { licence: found.license }) : t('plugins.found.licence'))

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
    <div v-if="own" class="catalog__own">
      <p class="catalog__own-text">{{ t('plugins.own.description') }}</p>
      <AppButton kind="secondary" icon="i-lucide-file-archive" :loading="installingFile" data-testid="install-file" @click="installOwn(false)">{{ t('plugins.own.file') }}</AppButton>
      <AppButton kind="secondary" icon="i-lucide-folder" :disabled="installingFile" data-testid="install-folder" @click="installOwn(true)">{{ t('plugins.own.folder') }}</AppButton>
    </div>
    <UAlert
      v-if="!searchError && plugins.unreachable.length > 0"
      color="warning"
      variant="subtle"
      icon="i-lucide-triangle-alert"
      :title="t('plugins.search.unreachable', { sources: plugins.unreachable.map(plugins.sourceName).join(', ') })"
      :description="t('plugins.search.unreachableDescription')"
      class="m-4 w-auto"
      data-testid="unreachable"
    />
    <UAlert v-if="searchError" color="error" variant="subtle" icon="i-lucide-circle-x" :title="t('plugins.search.failed')" :description="searchError" class="m-4 w-auto" />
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
        <ItemRow v-for="found in group.plugins" :key="`${found.source}/${found.id}`" :icon="group.icon" :title="found.title" :data-package="found.id">
          <template #badges>
            <span class="version">{{ found.version }}</span>
            <UBadge v-if="found.official" color="primary" variant="soft" class="rounded-full">{{ t('plugins.found.official') }}</UBadge>
            <UBadge v-if="found.verified && !found.official" color="success" variant="soft" class="rounded-full">{{ t('plugins.found.verified') }}</UBadge>
            <UBadge v-if="!found.compatible" color="neutral" variant="soft" class="rounded-full">{{ t('plugins.found.notForThisVersion') }}</UBadge>
          </template>
          <span v-if="found.description">{{ found.description }}</span>
          <span
            >{{ madeBy(found) ? t('plugins.found.idBy', { id: found.id, authors: madeBy(found) }) : found.id }} · {{ t('plugins.found.from') }}
            <span>{{ plugins.sourceName(found.source) }}</span></span
          >
          <span v-for="use in usesOf(found)" :key="use" data-testid="plugin-uses">{{ use }}</span>
          <span v-if="found.homePage || found.licensePage || found.license" class="links">
            <a v-if="found.homePage" :href="found.homePage" target="_blank" rel="noopener noreferrer" class="links__link">{{ t('plugins.found.homePage') }}</a>
            <a v-if="found.licensePage" :href="found.licensePage" target="_blank" rel="noopener noreferrer" class="links__link">{{ licenceOf(found) }}</a>
            <span v-else-if="found.license">{{ licenceOf(found) }}</span>
          </span>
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
    <PluginPublisherDialog :asking="asking" @answer="answer" />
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
.catalog__own {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
  padding: var(--space-3) var(--space-4);
  border-bottom: var(--line-thin) solid var(--color-border);
}
.catalog__own-text {
  flex: 1;
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.links {
  display: inline-flex;
  flex-wrap: wrap;
  column-gap: var(--space-3);
}
.links__link {
  color: var(--color-accent-strong);
}
.links__link:hover {
  text-decoration: underline;
}
.version {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
</style>
