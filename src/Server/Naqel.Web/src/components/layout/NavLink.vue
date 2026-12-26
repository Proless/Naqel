<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import { useCurrent } from '../../composables/useCurrent'
import type { Section } from '../../composables/useSections'

// A link to a section, or to a page of the settings: its icon, its name and a count, raised while it's shown, or, where
// the pages below it have links of their own, only while it's shown itself (exact)
const props = defineProps<{ section: Section; exact?: boolean }>()
const route = useRoute()
const isCurrent = useCurrent()
const current = computed(() => (props.exact ? route.path === props.section.to : isCurrent(props.section.to)))
</script>

<template>
  <RouterLink :to="section.to" class="nav-link" :aria-current="current ? 'page' : undefined">
    <UIcon :name="section.icon" class="nav-link__icon" aria-hidden="true" />
    <span class="nav-link__label">{{ section.label }}</span>
    <span v-if="section.count !== undefined" class="nav-link__count">{{ section.count }}</span>
  </RouterLink>
</template>

<style scoped>
.nav-link {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  min-height: var(--control-lg);
  padding: var(--space-1) var(--space-3);
  border: var(--line-thin) solid transparent;
  border-radius: var(--radius-md);
  color: var(--color-text-muted);
  font-weight: var(--weight-medium);
  transition: background-color var(--duration-fast) var(--ease-out);
}
.nav-link:hover {
  background: color-mix(in srgb, var(--color-surface-raised) 55%, transparent);
  color: var(--color-text);
}
.nav-link:focus-visible {
  outline: var(--line-medium) solid var(--color-accent);
  outline-offset: var(--focus-offset);
}
.nav-link[aria-current='page'] {
  border-color: var(--color-border);
  background: var(--color-surface-raised);
  box-shadow: var(--shadow-sm);
  color: var(--color-text);
  font-weight: var(--weight-semibold);
}
.nav-link__icon {
  flex: none;
  font-size: var(--icon-lg);
}
.nav-link[aria-current='page'] .nav-link__icon {
  color: var(--color-accent-strong);
}
.nav-link__label {
  flex: 1;
  min-width: 0;
  overflow-wrap: anywhere;
}
.nav-link__count {
  flex: none;
  min-width: var(--space-6);
  padding-inline: var(--space-2);
  border-radius: var(--radius-full);
  background: var(--color-accent-soft);
  color: var(--color-accent-strong);
  font-size: var(--text-xs);
  font-weight: var(--weight-semibold);
  line-height: var(--space-6);
  text-align: center;
}
</style>
