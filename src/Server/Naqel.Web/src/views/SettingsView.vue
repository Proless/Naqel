<script setup lang="ts">
import { computed, watchEffect } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'
import AppStatus from '../components/layout/AppStatus.vue'
import NavLink from '../components/layout/NavLink.vue'
import PageHeader from '../components/layout/PageHeader.vue'
import { useSections, type Section } from '../composables/useSections'
import { useWide } from '../composables/useWide'
import { useDesktop } from '../stores/desktop'
import { useServer } from '../stores/server'

// The settings: a page for each part, at its own address, and a menu of them beside it. Below 1024px the menu is a
// page of its own, /settings, which each page leads back to, with the connection, light or dark, and signing out,
// and About, which the side bar has on a wide screen; there, /settings shows the first page.
const { t } = useI18n()
const route = useRoute()
const router = useRouter()
const desktop = useDesktop()
const server = useServer()
const wide = useWide()
const { about } = useSections()

const pages = computed<Section[]>(() => [
  { label: t('nav.transfers'), icon: 'i-lucide-arrow-down-up', to: '/settings/transfers' },
  { label: t('nav.plugins'), icon: 'i-lucide-puzzle', to: '/settings/plugins' },
  { label: t('nav.accounts'), icon: 'i-lucide-user', to: '/settings/accounts' },
  // The desktop's window has no password or keys
  ...(server.access?.desktop ? [] : [{ label: t('nav.access'), icon: 'i-lucide-shield', to: '/settings/access' }]),
  { label: t('settings.appearance.title'), icon: 'i-lucide-palette', to: '/settings/appearance' },
  { label: t('settings.language.title'), icon: 'i-lucide-languages', to: '/settings/language' },
  ...(desktop.available || desktop.settingsInApp ? [{ label: t('settings.desktop.title'), icon: 'i-lucide-monitor', to: '/settings/desktop' }] : []),
])

const atMenu = computed(() => route.name === 'settings')
watchEffect(() => {
  if (atMenu.value && wide.value) void router.replace(pages.value[0]!.to)
})
</script>

<template>
  <div class="settings">
    <div v-if="wide || atMenu" class="settings__side">
      <p v-if="wide" class="settings__title headline" aria-hidden="true">{{ t('nav.settings') }}</p>
      <PageHeader v-else :title="t('nav.settings')" />
      <nav class="settings__menu" :aria-label="t('nav.settings')">
        <NavLink v-for="page in pages" :key="page.to" :section="page" />
      </nav>
      <div v-if="!wide" class="settings__status">
        <NavLink :section="about" />
        <AppStatus />
      </div>
    </div>
    <RouterView v-if="!atMenu" />
  </div>
</template>

<style scoped>
.settings {
  display: grid;
  grid-template-columns: var(--settings-menu-width) minmax(0, 1fr);
  gap: var(--space-6);
  align-items: start;
}
.settings__side {
  position: sticky;
  top: var(--space-5);
}
.settings__title {
  margin-bottom: var(--space-4);
  padding-inline: var(--space-3);
  font-size: var(--text-2xl);
  line-height: var(--control-lg);
}
.settings__menu {
  display: flex;
  flex-direction: column;
  gap: var(--space-1);
}
@media (max-width: 1023px) {
  .settings {
    grid-template-columns: minmax(0, 1fr);
  }
  .settings__side {
    position: static;
  }
  .settings__status {
    margin-top: var(--space-4);
    padding-top: var(--space-4);
    border-top: var(--line-thin) solid var(--color-border);
  }
}
</style>
