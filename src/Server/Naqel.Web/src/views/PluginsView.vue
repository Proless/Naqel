<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import { useToast } from '@nuxt/ui/composables'
import { computed, onMounted, ref } from 'vue'
import { NaqelError } from '../api/client'
import ConfirmDialog from '../components/common/ConfirmDialog.vue'
import ItemList from '../components/common/ItemList.vue'
import ItemRow from '../components/common/ItemRow.vue'
import PageHeader from '../components/layout/PageHeader.vue'
import PluginSettings from '../components/plugins/PluginSettings.vue'
import { canSwitch, packageAction, pluginBadge, type PluginInfo, type PluginPackage } from '../lib/plugins'
import { usePlugins } from '../stores/plugins'
import { useServer } from '../stores/server'

// The plugins: those installed, with their settings, turned off and on, and the catalog that installs more from the
// plugin sources in Settings. Everything takes effect at once; a plugin a running download uses can't be taken away
// until the download stops, which the server says when it refuses.
const plugins = usePlugins()
const server = useServer()
const toast = useToast()

const error = ref<string | null>(null)
async function load(): Promise<void> {
  error.value = null
  try {
    await plugins.load()
  } catch (failure) {
    error.value = messageOf(failure)
  }
}
onMounted(load)

const messageOf = (failure: unknown) => (failure instanceof NaqelError ? failure.message : String(failure))
const subtitle = computed(() =>
  plugins.loaded && plugins.installed.length > 0 ? `${plugins.installed.length} installed` : undefined,
)

// Settings, of a loaded plugin
const settingsOf = ref<PluginInfo | null>(null)
const settingsOpen = ref(false)
function openSettings(plugin: PluginInfo): void {
  settingsOf.value = plugin
  settingsOpen.value = true
}

// Turning a plugin off and on
const switching = ref<string | null>(null)
async function setEnabled(plugin: PluginInfo, enabled: boolean): Promise<void> {
  switching.value = plugin.id
  try {
    await plugins.setEnabled(plugin.id, enabled)
    await plugins.load()
  } catch (failure) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: `Couldn't turn ${plugin.name} ${enabled ? 'on' : 'off'}`, description: messageOf(failure) })
  } finally {
    switching.value = null
  }
}

const removing = ref<PluginInfo | null>(null)
const removeOpen = ref(false)
function menu(plugin: PluginInfo): DropdownMenuItem[] {
  return [
    {
      label: 'Remove',
      icon: 'i-lucide-trash-2',
      color: 'error',
      disabled: plugin.pendingRemoval,
      onSelect: () => {
        removing.value = plugin
        removeOpen.value = true
      },
    },
  ]
}

// The catalog
const query = ref('')
const searching = ref(false)
const searchError = ref<string | null>(null)
const installing = ref<string | null>(null)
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
async function install(found: PluginPackage): Promise<void> {
  installing.value = found.id
  try {
    await plugins.install(found.id, found.version)
    await plugins.load()
    const plugin = plugins.all.find((each) => each.id.toLowerCase() === found.id.toLowerCase())
    if (plugin?.status === 'Failed') {
      toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: `${found.title} ${found.version} is installed, but didn't load`, description: plugin.problem ?? undefined })
    } else if (plugin?.status === 'Pending' || plugin?.pendingVersion) {
      toast.add({ color: 'info', icon: 'i-lucide-refresh-cw', title: `${found.title} ${found.version} installs when ${server.access?.desktop ? 'Naqel' : 'the server'} starts next` })
    } else {
      toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: `${found.title} ${found.version} is installed` })
    }
  } catch (failure) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: `Couldn't install ${found.title}`, description: messageOf(failure) })
  } finally {
    installing.value = null
  }
}
</script>

<template>
  <div class="page">
    <PageHeader title="Plugins" :subtitle="subtitle" />

    <UAlert
      v-if="plugins.restartNeeded"
      color="info"
      variant="subtle"
      icon="i-lucide-refresh-cw"
      :title="server.access?.desktop ? 'Restart Naqel to finish' : 'Restart the server to finish'"
      :description="server.access?.desktop ? 'A plugin whose files were still in use changes when Naqel starts next: quit it from the tray, and start it again.' : 'A plugin whose files were still in use changes when the server starts next.'"
      class="mb-6"
      data-testid="restart-needed"
    />

    <h2 class="heading">Installed</h2>
    <ItemList label="Installed plugins" :loaded="plugins.loaded" :count="plugins.installed.length" :error="error" data-testid="plugins" @retry="load">
      <ItemRow
        v-for="plugin in plugins.installed"
        :key="plugin.id"
        icon="i-lucide-puzzle"
        :title="plugin.name"
        :muted="plugin.status !== 'Loaded' || plugin.pendingRemoval"
        :data-plugin="plugin.id"
      >
        <template #badges>
          <span v-if="plugin.version" class="tabular version">{{ plugin.version }}</span>
          <UBadge v-if="pluginBadge(plugin)" :color="pluginBadge(plugin)!.color" variant="soft" class="rounded-full">{{ pluginBadge(plugin)!.label }}</UBadge>
        </template>
        <span v-if="plugin.description">{{ plugin.description }}</span>
        <!-- One waiting to install is known only by its id until it loads -->
        <span v-if="plugin.id !== plugin.name || plugin.authors">
          <template v-if="plugin.id !== plugin.name">{{ plugin.id }}</template><template v-if="plugin.id !== plugin.name && plugin.authors"> · </template><template v-if="plugin.authors">by {{ plugin.authors }}</template>
        </span>
        <span v-if="plugin.problem" class="problem">{{ plugin.problem }}</span>
        <template #actions>
          <USwitch
            v-if="canSwitch(plugin)"
            :model-value="plugin.status !== 'Disabled'"
            :loading="switching === plugin.id"
            :disabled="switching !== null"
            :aria-label="`Use ${plugin.name}`"
            data-testid="plugin-switch"
            @update:model-value="(on: boolean) => setEnabled(plugin, on)"
          />
          <UButton v-if="plugin.status === 'Loaded'" color="neutral" variant="outline" icon="i-lucide-sliders-horizontal" @click="openSettings(plugin)">Settings</UButton>
          <UDropdownMenu :items="menu(plugin)" :content="{ align: 'end' }">
            <UButton icon="i-lucide-ellipsis" color="neutral" variant="ghost" :aria-label="`More for ${plugin.name}`" />
          </UDropdownMenu>
        </template>
      </ItemRow>
      <template #empty>
        <UEmpty
          icon="i-lucide-puzzle"
          title="No plugins installed"
          description="Plugins add protocols, sites and kinds of storage. Find them in the catalog below."
          variant="naked"
          class="py-10"
        />
      </template>
    </ItemList>

    <h2 class="heading heading--spaced">Catalog</h2>
    <section class="catalog" aria-label="Catalog">
      <form class="catalog__search" role="search" @submit.prevent="search">
        <UInput v-model="query" icon="i-lucide-search" placeholder="Search the plugin sources" aria-label="Search the catalog" class="flex-1" />
        <UButton type="submit" color="neutral" variant="outline" :loading="searching">Search</UButton>
      </form>
      <UAlert v-if="searchError" color="error" variant="subtle" icon="i-lucide-circle-x" title="Couldn't search the catalog" :description="searchError" class="m-4" />
      <UEmpty
        v-else-if="plugins.found === null"
        icon="i-lucide-search"
        title="Search the catalog"
        description="Search with nothing typed to see every plugin the sources have. The sources are in Settings."
        :actions="[{ label: 'Settings', icon: 'i-lucide-settings', color: 'neutral', variant: 'outline', to: '/settings' }]"
        variant="naked"
        class="py-10"
      />
      <UEmpty
        v-else-if="plugins.found.length === 0"
        icon="i-lucide-search-x"
        title="Nothing found"
        :description="query ? `No plugin in the sources matches “${query}”.` : 'The sources have no plugins.'"
        variant="naked"
        class="py-10"
      />
      <ul v-else class="catalog__rows" data-testid="catalog">
        <ItemRow v-for="found in plugins.found" :key="`${found.source}/${found.id}`" icon="i-lucide-package" :title="found.title" :data-package="found.id">
          <template #badges>
            <span class="tabular version">{{ found.version }}</span>
            <UBadge v-if="!found.compatible" color="neutral" variant="soft" class="rounded-full">Not for this version of Naqel</UBadge>
          </template>
          <span v-if="found.description">{{ found.description }}</span>
          <span>{{ found.id }}<template v-if="found.authors"> · by {{ found.authors }}</template> · from <span class="mono">{{ found.source }}</span></span>
          <template #actions>
            <UButton
              :color="packageAction(found, plugins.all).enabled ? 'primary' : 'neutral'"
              :variant="packageAction(found, plugins.all).enabled ? 'solid' : 'ghost'"
              :disabled="!packageAction(found, plugins.all).enabled"
              :loading="installing === found.id"
              :aria-label="`${packageAction(found, plugins.all).label} ${found.title}`"
              @click="install(found)"
            >
              {{ packageAction(found, plugins.all).label }}
            </UButton>
          </template>
        </ItemRow>
      </ul>
    </section>

    <PluginSettings v-model:open="settingsOpen" :plugin="settingsOf" />
    <ConfirmDialog
      v-model:open="removeOpen"
      :title="`Remove ${removing?.name}?`"
      description="It's unloaded and removed at once. Locations and accounts that need it stop working until it's installed again."
      action="Remove"
      danger
      :run="() => plugins.remove(removing!.id)"
    />
  </div>
</template>

<style scoped>
.page {
  max-width: var(--content-max-width);
}
.heading {
  margin-bottom: var(--space-3);
  font-size: var(--text-base);
  font-weight: var(--weight-semibold);
}
.heading--spaced {
  margin-top: var(--space-8);
}
.version {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.problem {
  color: var(--color-danger);
}
.catalog {
  border: 1px solid var(--color-border);
  border-radius: var(--radius-lg);
  background: var(--color-bg);
  overflow: hidden;
}
.catalog__search {
  display: flex;
  gap: var(--space-2);
  padding: var(--space-3) var(--space-4);
  border-bottom: 1px solid var(--color-border);
  background: var(--color-bg-subtle);
}
.catalog__rows {
  margin: 0;
  padding: 0;
  list-style: none;
}
</style>
