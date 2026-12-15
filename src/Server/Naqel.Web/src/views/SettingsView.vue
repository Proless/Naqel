<script setup lang="ts">
import type { NavigationMenuItem } from '@nuxt/ui'
import { useMediaQuery } from '@vueuse/core'
import { computed, watchEffect, type Component } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'
import { useDesktop } from '../stores/desktop'
import { useServer } from '../stores/server'
import PageHeader from '../components/layout/PageHeader.vue'
import PluginSources from '../components/plugins/PluginSources.vue'
import DesktopOptions from '../components/settings/DesktopOptions.vue'
import TransferSettings from '../components/settings/TransferSettings.vue'
import AppearanceSettings from '../components/settings/AppearanceSettings.vue'
import LanguageSettings from '../components/settings/LanguageSettings.vue'
import PageSection from '../components/common/PageSection.vue'

// Naqel's own settings: the transfers', where the catalog finds plugins, how the UI looks and the language it speaks,
// and in the desktop app its own options, a page for each
// at its own address (/settings/appearance), chosen in a menu of their own beside it, and above it as tabs below
// 1024px. The server's password and keys are in Access. Parts a design
// draws: part-settings-menu for the menu, and the menu's links are part-settings-link.
const { t, te } = useI18n()
const route = useRoute()
const router = useRouter()
const desktop = useDesktop()
const server = useServer()
const wide = useMediaQuery('(min-width: 1024px)')

// Each page is named settings.<page>.title and holds sections, each titled and described by settings.<section>; a
// page of one section is that section
type Section = { id: string; component: Component }
const page = (id: string, icon: string, sections: Section[]) => ({ id, icon, sections })
const pages = computed(() => [
  page('transfers', 'i-lucide-arrow-down-up', [{ id: 'transfers', component: TransferSettings }]),
  page('plugins', 'i-lucide-puzzle', [{ id: 'pluginSources', component: PluginSources }]),
  page('appearance', 'i-lucide-palette', [{ id: 'appearance', component: AppearanceSettings }]),
  page('language', 'i-lucide-languages', [{ id: 'language', component: LanguageSettings }]),
  ...(desktop.available ? [page('desktop', 'i-lucide-monitor', [{ id: 'desktop', component: DesktopOptions }])] : []),
])
const requested = computed(() => (typeof route.params.section === 'string' ? route.params.section : ''))
const shown = computed(() => pages.value.find((page) => page.id === requested.value) ?? null)

// /settings, and a page there isn't, show the first; Desktop's waits while the desktop app may still answer
const waitingForApp = computed(() => requested.value === 'desktop' && server.access?.desktop === true && !desktop.known)
watchEffect(() => {
  if (route.name === 'settings' && !shown.value && !waitingForApp.value) {
    void router.replace({ name: 'settings', params: { section: pages.value[0]!.id } })
  }
})

const items = computed<NavigationMenuItem[]>(() =>
  pages.value.map((page) => ({ label: t(`settings.${page.id}.title`), icon: wide.value ? page.icon : undefined, to: `/settings/${page.id}` })),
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
      <div v-if="shown" :key="shown.id">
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
