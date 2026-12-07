<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import { useToast } from '@nuxt/ui/composables'
import { computed, onMounted, ref } from 'vue'
import { NaqelError } from '../api/client'
import ConfirmDialog from '../components/common/ConfirmDialog.vue'
import ItemList from '../components/common/ItemList.vue'
import ItemRow from '../components/common/ItemRow.vue'
import PageHeader from '../components/layout/PageHeader.vue'
import PluginCatalog from '../components/plugins/PluginCatalog.vue'
import PluginSources from '../components/settings/PluginSources.vue'
import SettingsSection from '../components/settings/SettingsSection.vue'
import PluginSettings from '../components/plugins/PluginSettings.vue'
import { canSwitch, pluginBadge, type PluginInfo } from '../lib/plugins'
import { usePlugins } from '../stores/plugins'
import { useServer } from '../stores/server'

// The plugins: those installed, with their settings, turned off and on, the catalog that installs more, and the
// plugin sources it searches. Everything takes effect at once; a plugin a running download uses can't be taken away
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
    <PluginCatalog />

    <SettingsSection id="sources" title="Plugin sources" description="Where the catalog finds plugins to install.">
      <PluginSources />
    </SettingsSection>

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
</style>
