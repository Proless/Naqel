<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import LocationDialog from '../locations/LocationDialog.vue'
import AppLogo from './AppLogo.vue'
import AppStatus from './AppStatus.vue'
import NavLink from './NavLink.vue'
import NavSection from './NavSection.vue'
import { useSections } from '../../composables/useSections'

// The side bar: Naqel's name, the sections, each with what's on its page below it where that has pages of its own, as the
// locations do, and at its foot the settings, About, the connection, light or dark, and signing out. Below 1024px
// BottomBar takes its place.
const { sections, settings, about, addingLocation } = useSections()
const { t } = useI18n()
</script>

<template>
  <aside class="side">
    <RouterLink to="/" class="side__brand"><AppLogo /></RouterLink>
    <nav class="side__nav" :aria-label="t('nav.sections')">
      <NavSection v-for="section in sections" :key="section.to" :section="section" />
      <NavLink class="side__settings" :section="settings" />
      <NavLink :section="about" />
    </nav>
    <AppStatus class="side__status" />
    <LocationDialog v-model:open="addingLocation" />
  </aside>
</template>

<style scoped>
.side {
  position: sticky;
  top: 0;
  display: flex;
  flex-direction: column;
  height: 100dvh;
  padding: var(--space-4);
  border-inline-end: var(--line-thin) solid var(--color-border);
  background: var(--color-surface-side);
}
.side__brand {
  align-self: flex-start;
  margin-bottom: var(--space-4);
  padding-inline: var(--space-2);
  border-radius: var(--radius-sm);
}
.side__nav {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: var(--space-1);
  /* A long list of locations scrolls; the space around keeps the links' focus and shadow whole */
  overflow-y: auto;
  margin-inline: calc(-1 * var(--space-1));
  padding: var(--space-1);
}
.side__brand:focus-visible {
  outline: var(--line-medium) solid var(--color-accent);
  outline-offset: var(--focus-offset);
}
.side__settings {
  margin-top: auto;
}
.side__status {
  margin-top: var(--space-2);
  padding-top: var(--space-2);
  border-top: var(--line-thin) solid var(--color-border);
}
</style>
