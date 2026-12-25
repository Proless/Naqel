<script setup lang="ts">
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRouter } from 'vue-router'
import LocationDialog from '../locations/LocationDialog.vue'
import AppLogo from './AppLogo.vue'
import AppStatus from './AppStatus.vue'
import NavLink from './NavLink.vue'
import { useSections } from '../../composables/useSections'
import { iconOf } from '../../lib/locations'
import { useLocations } from '../../stores/locations'

// The side bar: Naqel's name, the transfers and the plugins' pages, the locations, each leading to its files, and at its
// foot the settings, the connection, light or dark, and signing out. Below 1024px BottomBar takes its place.
const { sections, settings } = useSections()
const locations = useLocations()
const { t } = useI18n()
const router = useRouter()
const adding = ref(false)
const filesOf = (name: string) => router.resolve({ name: 'location-files', params: { name } }).path
</script>

<template>
  <aside class="side">
    <RouterLink to="/" class="side__brand"><AppLogo /></RouterLink>
    <nav class="side__nav" :aria-label="t('nav.sections')">
      <NavLink v-for="section in sections" :key="section.to" :section="section" />
      <div class="side__locations">
        <RouterLink to="/locations" class="side__heading">{{ t('nav.locations') }}</RouterLink>
        <NavLink v-for="location in locations.all" :key="location.name" :section="{ label: location.name, icon: iconOf(location), to: filesOf(location.name) }" />
        <button type="button" class="side__add" :disabled="!locations.loaded" @click="adding = true">
          <UIcon name="i-lucide-plus" class="side__add-icon" aria-hidden="true" />{{ t('locations.new') }}
        </button>
      </div>
      <NavLink class="side__settings" :section="settings" />
    </nav>
    <AppStatus class="side__status" />
    <LocationDialog v-model:open="adding" />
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
.side__locations {
  display: flex;
  flex-direction: column;
  gap: var(--space-0-5);
  margin-block: var(--space-2) var(--space-4);
  padding-top: var(--space-3);
  border-top: var(--line-thin) solid var(--color-border);
}
.side__heading {
  align-self: flex-start;
  margin-bottom: var(--space-1);
  padding-inline: var(--space-3);
  border-radius: var(--radius-sm);
  font-size: var(--text-sm);
  font-weight: var(--weight-semibold);
}
.side__heading:hover {
  color: var(--color-accent-strong);
}
.side__add {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  min-height: var(--control-lg);
  padding-inline: var(--space-3);
  border-radius: var(--radius-md);
  color: var(--color-accent-strong);
  font-weight: var(--weight-medium);
  cursor: pointer;
}
.side__add:hover:not(:disabled) {
  text-decoration: underline;
  text-underline-offset: var(--underline-offset);
}
.side__add-icon {
  flex: none;
  font-size: var(--icon-lg);
}
.side__brand:focus-visible,
.side__heading:focus-visible,
.side__add:focus-visible {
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
