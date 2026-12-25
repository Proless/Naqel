<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import type { DropdownMenuItem } from '@nuxt/ui'
import { useToast } from '@nuxt/ui/composables'
import { computed, onMounted, ref } from 'vue'
import { serverMessage } from '../../api/client'
import ConfirmDialog from '../../components/common/ConfirmDialog.vue'
import ItemList from '../../components/common/ItemList.vue'
import ItemRow from '../../components/common/ItemRow.vue'
import PageSheet from '../../components/common/PageSheet.vue'
import PageHeader from '../../components/layout/PageHeader.vue'
import PluginCatalogDialog from '../../components/plugins/PluginCatalogDialog.vue'
import { usePluginInstall } from '../../composables/usePluginInstall'
import { byCategory, canSwitch, pluginBadge, type PluginInfo } from '../../lib/plugins'
import { usePlugins } from '../../stores/plugins'
import { useEngines } from '../../stores/engines'
import { factsLine } from '../../lib/facts'
import { messageOf } from '../../lib/errors'
import { useServer } from '../../stores/server'
import { translatePlugin } from '../../i18n/plugins'

// The plugins: those installed, a sheet for each category, turned off and on, how their engines run, and the catalog
// that installs more; a loaded plugin's Settings leads to its page, and Plugin sources to where the catalog looks.
// Everything takes effect at once; a plugin a running transfer uses can't be taken away until the transfer stops,
// which the server says when it refuses.
const plugins = usePlugins()
const engines = useEngines()
// What its engines say about themselves, such as "Port 6881 · DHT nodes 312"
const status = (plugin: PluginInfo) => {
  const facts = engines.factsOf(plugin.id)
  return factsLine(facts, plugin.id, facts.length)
}
const server = useServer()
const toast = useToast()
const { t } = useI18n()

const groups = computed(() => byCategory(plugins.installed))

const error = ref<string | null>(null)
async function load(): Promise<void> {
  error.value = null
  try {
    await plugins.load()
  } catch (failure) {
    error.value = messageOf(failure)
  }
}
onMounted(() => {
  void load()
  void plugins.checkUpdates()
})

// Adding one from the catalog, and updating one the catalog has a newer version of
const adding = ref(false)
const { installing, install } = usePluginInstall()

// Turning a plugin off and on
const switching = ref<string | null>(null)
async function setEnabled(plugin: PluginInfo, enabled: boolean): Promise<void> {
  switching.value = plugin.id
  try {
    await plugins.setEnabled(plugin.id, enabled)
    await plugins.load()
  } catch (failure) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t(enabled ? 'plugins.turnOnFailed' : 'plugins.turnOffFailed', { name: plugin.name }), description: messageOf(failure) })
  } finally {
    switching.value = null
  }
}

const removing = ref<PluginInfo | null>(null)
const removeOpen = ref(false)
function menu(plugin: PluginInfo): DropdownMenuItem[] {
  return [
    {
      label: t('plugins.remove'),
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
    <PageHeader :title="t('nav.plugins')">
      <AppButton kind="secondary" icon="i-lucide-package" to="/settings/plugin-sources" data-testid="plugin-sources">{{ t('settings.pluginSources.title') }}</AppButton>
      <AppButton kind="primary" icon="i-lucide-plus" data-testid="add-plugin" @click="adding = true">{{ t('plugins.add') }}</AppButton>
    </PageHeader>

    <UAlert
      v-if="plugins.restartNeeded"
      color="info"
      variant="subtle"
      icon="i-lucide-refresh-cw"
      :title="server.access?.desktop ? t('plugins.restartNaqel') : t('plugins.restartServer')"
      :description="server.access?.desktop ? t('plugins.restartNaqelDescription') : t('plugins.restartServerDescription')"
      class="mb-6"
      data-testid="restart-needed"
    />

    <div data-testid="plugins">
      <template v-if="plugins.loaded && groups.length > 0">
        <PageSheet v-for="group in groups" :key="group.category" :title="group.title" :count="group.plugins.length" :data-category="group.category">
          <ul>
            <ItemRow
              v-for="plugin in group.plugins"
              :key="plugin.id"
              icon="i-lucide-puzzle"
              :title="plugin.name"
              :muted="plugin.status !== 'Loaded' || plugin.pendingRemoval"
              :data-plugin="plugin.id"
            >
              <template #badges>
                <span v-if="plugin.version" class="version">{{ plugin.version }}</span>
                <UBadge v-if="pluginBadge(plugin)" :color="pluginBadge(plugin)!.color" variant="soft" class="rounded-full">{{ pluginBadge(plugin)!.label }}</UBadge>
              </template>
              <span v-if="plugin.description">{{ translatePlugin(plugin.id, 'description', plugin.description) }}</span>
              <!-- One waiting to install is known only by its id until it loads -->
              <span v-if="plugin.id !== plugin.name || plugin.authors">
                <bdi v-if="plugin.id !== plugin.name">{{ plugin.id }}</bdi><template v-if="plugin.id !== plugin.name && plugin.authors"> · </template><template v-if="plugin.authors">{{ t('plugins.by', { authors: plugin.authors }) }}</template>
              </span>
              <span v-if="status(plugin)" data-testid="plugin-status">{{ status(plugin) }}</span>
              <span v-if="plugin.problem" class="problem">{{ serverMessage(plugin.problemKey, plugin.problemArguments, plugin.problem) }}</span>
              <template #actions>
                <USwitch
                  v-if="canSwitch(plugin)"
                  :model-value="plugin.status !== 'Disabled'"
                  :loading="switching === plugin.id"
                  :disabled="switching !== null"
                  :aria-label="t('plugins.use', { name: plugin.name })"
                  data-testid="plugin-switch"
                  @update:model-value="(on: boolean) => setEnabled(plugin, on)"
                />
                <AppButton
                  v-if="plugins.updateFor(plugin.id)"
                  kind="primary"
                  icon="i-lucide-arrow-up-circle"
                  :loading="installing === plugin.id"
                  :disabled="installing !== null"
                  :aria-label="t('plugins.updateLabel', { name: plugin.name, version: plugins.updateFor(plugin.id)!.version })"
                  data-testid="plugin-update"
                  @click="install(plugins.updateFor(plugin.id)!)"
                >
                  {{ t('plugins.updateTo', { version: plugins.updateFor(plugin.id)!.version }) }}
                </AppButton>
                <AppButton kind="secondary" v-if="plugin.status === 'Loaded' && plugin.hasSettings" icon="i-lucide-sliders-horizontal" :to="`/settings/plugins/${encodeURIComponent(plugin.id)}`">{{ t('plugins.settings') }}</AppButton>
                <UDropdownMenu :items="menu(plugin)" :content="{ align: 'end' }">
                  <AppButton kind="quiet" icon="i-lucide-ellipsis" :aria-label="t('plugins.more', { name: plugin.name })" />
                </UDropdownMenu>
              </template>
            </ItemRow>
          </ul>
        </PageSheet>
      </template>
      <ItemList v-else :label="t('plugins.installedPlugins')" :loaded="plugins.loaded" :count="0" :error="error" @retry="load">
        <template #empty>
          <UEmpty
            icon="i-lucide-puzzle"
            :title="t('plugins.empty.title')"
            :description="t('plugins.empty.description')"
            variant="naked"
            class="py-10"
          />
        </template>
      </ItemList>
    </div>

    <PluginCatalogDialog v-model:open="adding" :title="t('plugins.addTitle')" />

    <ConfirmDialog
      v-model:open="removeOpen"
      :title="t('plugins.removeTitle', { name: removing?.name })"
      :description="t('plugins.removeDescription')"
      :action="t('plugins.remove')"
      danger
      :run="() => plugins.remove(removing!.id)"
    />
  </div>
</template>

<style scoped>
.version {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.problem {
  color: var(--color-danger);
}
</style>
