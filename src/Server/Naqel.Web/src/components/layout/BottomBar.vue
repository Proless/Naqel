<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { useCurrent } from '../../composables/useCurrent'
import { useSections, type Section } from '../../composables/useSections'

// The sections below 1024px, as on a phone: a bar at the bottom, five at most. Where the plugins have more pages than
// there's room for, More has the rest.
const { sections, settings } = useSections()
const { t } = useI18n()
const isCurrent = useCurrent()

const room = 5
const all = computed<Section[]>(() => [...sections.value, { label: t('nav.locations'), icon: 'i-lucide-folder', to: '/locations' }, settings.value])
const crowded = computed(() => all.value.length > room)
// The transfers, the locations and the settings are always there, so what's left out are plugins' pages
const pages = computed(() => sections.value.slice(1))
const shown = computed(() => (crowded.value ? all.value.filter((section) => !pages.value.includes(section) || section === pages.value[0]) : all.value))
const more = computed<DropdownMenuItem[]>(() => pages.value.slice(1).map(({ label, icon, to }) => ({ label, icon, to })))
</script>

<template>
  <nav class="bar" :aria-label="t('nav.sections')">
    <RouterLink v-for="section in shown" :key="section.to" :to="section.to" class="bar__link" :aria-current="isCurrent(section.to) ? 'page' : undefined">
      <UIcon :name="section.icon" class="bar__icon" aria-hidden="true" />
      <span class="bar__label">{{ section.label }}</span>
    </RouterLink>
    <UDropdownMenu v-if="crowded" :items="more" :content="{ align: 'end' }">
      <button type="button" class="bar__link">
        <UIcon name="i-lucide-ellipsis" class="bar__icon" aria-hidden="true" />
        <span class="bar__label">{{ t('nav.more') }}</span>
      </button>
    </UDropdownMenu>
  </nav>
</template>

<style scoped>
.bar {
  position: fixed;
  inset-block-end: 0;
  inset-inline: 0;
  z-index: var(--z-sticky);
  display: flex;
  padding-inline: var(--space-2);
  padding-bottom: env(safe-area-inset-bottom);
  border-top: var(--line-thin) solid var(--color-border);
  background: var(--color-surface-raised);
}
.bar__link {
  display: flex;
  /* A longer label takes more of the bar than a shorter one */
  flex: 1 1 auto;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: var(--space-0-5);
  min-width: 0;
  min-height: var(--bar-height);
  padding-inline: var(--space-0-5);
  border-radius: var(--radius-md);
  color: var(--color-text-muted);
  font-size: var(--text-xs);
  font-weight: var(--weight-medium);
}
.bar__link[aria-current='page'] {
  color: var(--color-accent-strong);
  font-weight: var(--weight-semibold);
}
.bar__link:focus-visible {
  outline: var(--line-medium) solid var(--color-accent);
  outline-offset: calc(-1 * var(--space-1));
}
.bar__icon {
  flex: none;
  font-size: var(--text-xl);
}
.bar__label {
  overflow: hidden;
  max-width: 100%;
  text-overflow: ellipsis;
  white-space: nowrap;
}
</style>
