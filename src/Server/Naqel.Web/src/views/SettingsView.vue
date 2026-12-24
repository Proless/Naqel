<script setup lang="ts">
import type { NavigationMenuItem } from '@nuxt/ui'
import { useMediaQuery } from '@vueuse/core'
import { computed, onMounted, watchEffect, type Component } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'
import { useDesktop } from '../stores/desktop'
import { usePlugins } from '../stores/plugins'
import { useServer } from '../stores/server'
import PageHeader from '../components/layout/PageHeader.vue'
import PluginSettings from '../components/plugins/PluginSettings.vue'
import PluginSettingsList from '../components/plugins/PluginSettingsList.vue'
import PluginSources from '../components/plugins/PluginSources.vue'
import DesktopOptions from '../components/settings/DesktopOptions.vue'
import TransferSettings from '../components/settings/TransferSettings.vue'
import DestinationRules from '../components/settings/DestinationRules.vue'
import ResolverOrder from '../components/settings/ResolverOrder.vue'
import AppearanceSettings from '../components/settings/AppearanceSettings.vue'
import LanguageSettings from '../components/settings/LanguageSettings.vue'
import PageSection from '../components/common/PageSection.vue'

// Naqel's own settings: the transfers', where the catalog finds plugins, how the UI looks and the language it speaks,
// and in the desktop app its own options, a page for each at its own address (/settings/appearance), and a page for
// each loaded plugin with settings or lists of its own (/settings/plugins/<id>), chosen in a menu of their own beside
// it, the plugins' below Plugins. Below 1024px the menu is a row of tabs above it, without the plugins, which Plugins'
// page lists instead. The server's password and keys are in Access. Parts a design draws: part-settings-menu for the
// menu, and the menu's links are part-settings-link.
const { t, te } = useI18n()
const route = useRoute()
const router = useRouter()
const desktop = useDesktop()
const server = useServer()
const plugins = usePlugins()
const wide = useMediaQuery('(min-width: 1024px)')
onMounted(() => void plugins.load().catch(() => undefined))

// Each page is named settings.<page>.title and holds sections, each titled and described by settings.<section>; a
// page of one section is that section
type Section = { id: string; component: Component }
const page = (id: string, icon: string, sections: Section[]) => ({ id, icon, sections })
const pages = computed(() => [
  page('transfers', 'i-lucide-arrow-down-up', [{ id: 'transfers', component: TransferSettings }, { id: 'rules', component: DestinationRules }, { id: 'resolvers', component: ResolverOrder }]),
  page('plugins', 'i-lucide-puzzle', [...(wide.value ? [] : [{ id: 'pluginSettings', component: PluginSettingsList }]), { id: 'pluginSources', component: PluginSources }]),
  page('appearance', 'i-lucide-palette', [{ id: 'appearance', component: AppearanceSettings }]),
  page('language', 'i-lucide-languages', [{ id: 'language', component: LanguageSettings }]),
  ...(desktop.available ? [page('desktop', 'i-lucide-monitor', [{ id: 'desktop', component: DesktopOptions }])] : []),
])
const param = (name: string) => (typeof route.params[name] === 'string' ? (route.params[name] as string) : '')
const requested = computed(() => param('section'))
const requestedPlugin = computed(() => (requested.value === 'plugins' ? param('item') : ''))
const plugin = computed(() => (requestedPlugin.value ? (plugins.withSettings.find((each) => each.id === requestedPlugin.value) ?? null) : null))
const shown = computed(() => (param('item') && !plugin.value ? null : (pages.value.find((page) => page.id === requested.value) ?? null)))

// /settings, and a page there isn't, show the first, and a plugin without one Plugins'; Desktop's waits while the
// desktop app may still answer, and a plugin's until the plugins are listed
const waitingForApp = computed(() => requested.value === 'desktop' && server.access?.desktop === true && !desktop.known)
watchEffect(() => {
  if (route.name !== 'settings' || shown.value || waitingForApp.value) return
  if (requestedPlugin.value) {
    if (plugins.loaded) void router.replace({ name: 'settings', params: { section: 'plugins' } })
  } else {
    void router.replace({ name: 'settings', params: { section: pages.value[0]!.id } })
  }
})

const pluginItems = computed<NavigationMenuItem[]>(() =>
  plugins.withSettings.map((each) => ({ label: each.name, to: `/settings/plugins/${encodeURIComponent(each.id)}` })),
)
// Beside the page, Plugins holds its plugins, always open, and is current only on its own page
const items = computed<NavigationMenuItem[]>(() =>
  pages.value.map((page) => ({
    label: t(`settings.${page.id}.title`),
    icon: wide.value ? page.icon : undefined,
    to: `/settings/${page.id}`,
    ...(page.id === 'plugins' && wide.value ? { exact: true, open: true, children: pluginItems.value, ui: { linkTrailing: 'hidden' } } : {}),
  })),
)
// As tabs their words stay whole, and the row scrolls if they don't fit
const ui = computed(() => (wide.value ? { link: 'part-settings-link' } : { link: 'part-settings-link', item: 'shrink-0', linkLabel: 'overflow-visible' }))
</script>

<template>
  <div class="page">
    <PageHeader :title="t('nav.settings')" />
    <div class="settings">
      <nav class="settings__menu part-settings-menu" :aria-label="t('settings.menu')">
        <UNavigationMenu :items="items" :orientation="wide ? 'vertical' : 'horizontal'" highlight highlight-color="primary" :ui="ui" />
      </nav>
      <PluginSettings v-if="plugin" :key="plugin.id" :plugin="plugin" />
      <div v-else-if="shown" :key="shown.id">
        <PageSection v-for="section in shown.sections" :id="section.id" :key="section.id" :title="t(`settings.${section.id}.title`)" :description="te(`settings.${section.id}.description`) ? t(`settings.${section.id}.description`) : undefined">
          <component :is="section.component" />
        </PageSection>
      </div>
    </div>
  </div>
</template>

<style scoped>
.page {
  max-width: var(--content-max-width);
}
.settings {
  display: grid;
  grid-template-columns: var(--settings-menu-width) minmax(0, 1fr);
  gap: var(--space-8);
  align-items: start;
}
.settings__menu {
  position: sticky;
  top: var(--space-4);
}
@media (max-width: 1023px) {
  .settings {
    grid-template-columns: minmax(0, 1fr);
    gap: var(--space-6);
  }
  .settings__menu {
    position: static;
    overflow-x: auto;
    border-bottom: var(--line-thin) solid var(--color-border);
  }
}
</style>
