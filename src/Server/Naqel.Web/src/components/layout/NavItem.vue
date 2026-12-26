<script setup lang="ts">
import { useCurrent } from '../../composables/useCurrent'
import type { SectionItem } from '../../composables/useSections'
import ShareBar from '../common/ShareBar.vue'

// Something on a section's page, such as a location, below the section in the side bar: its name, what there is to say of
// it, and how full it is, raised while its page is shown
defineProps<{ item: SectionItem }>()
const isCurrent = useCurrent()
</script>

<template>
  <RouterLink :to="item.to" class="nav-item" :aria-current="isCurrent(item.to) ? 'page' : undefined">
    <span class="nav-item__text">
      <span class="nav-item__label"><bdi>{{ item.label }}</bdi></span>
      <span v-if="item.note" class="nav-item__note">{{ item.note }}</span>
      <ShareBar :share="item.taken" />
    </span>
  </RouterLink>
</template>

<style scoped>
.nav-item {
  display: flex;
  gap: var(--space-3);
  padding: var(--space-2) var(--space-3);
  border: var(--line-thin) solid transparent;
  border-radius: var(--radius-md);
  color: var(--color-text-muted);
  transition: background-color var(--duration-fast) var(--ease-out);
}
.nav-item:hover {
  background: color-mix(in srgb, var(--color-surface-raised) 55%, transparent);
}
.nav-item:focus-visible {
  outline: var(--line-medium) solid var(--color-accent);
  outline-offset: var(--focus-offset);
}
.nav-item[aria-current='page'] {
  border-color: var(--color-border);
  background: var(--color-surface-raised);
  box-shadow: var(--shadow-sm);
}
.nav-item__text {
  display: flex;
  flex: 1;
  flex-wrap: wrap;
  align-items: baseline;
  justify-content: space-between;
  gap: var(--space-1) var(--space-2);
  min-width: 0;
}
.nav-item__label {
  min-width: 0;
  color: var(--color-text);
  font-weight: var(--weight-medium);
  overflow-wrap: anywhere;
}
.nav-item__note {
  font-size: var(--text-xs);
  white-space: nowrap;
}
</style>
