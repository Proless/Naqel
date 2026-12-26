<script setup lang="ts">
import type { Section } from '../../composables/useSections'
import NavItem from './NavItem.vue'
import NavLink from './NavLink.vue'

// A section in the side bar: a link to its page, with a button for one more of what's on it, and below, set in, a link to
// each of those (`items`). While one of them is shown, that one is current, not the section
defineProps<{ section: Section }>()
</script>

<template>
  <div class="nav-section">
    <div class="nav-section__head">
      <NavLink class="nav-section__link" :section="section" :exact="section.items !== undefined" />
      <AppButton v-if="section.add" kind="quiet" square icon="i-lucide-plus" :aria-label="section.add.label" :title="section.add.label" :disabled="section.add.disabled" @click="section.add.run" />
    </div>
    <div v-if="section.items?.length" class="nav-section__items">
      <NavItem v-for="item in section.items" :key="item.to" :item="item" />
    </div>
  </div>
</template>

<style scoped>
.nav-section__head {
  display: flex;
  align-items: center;
  gap: var(--space-1);
}
.nav-section__link {
  flex: 1;
}
/* Below the middle of the section's icon, as part of it */
.nav-section__items {
  display: flex;
  flex-direction: column;
  gap: var(--space-0-5);
  margin-block-start: var(--space-1);
  margin-inline-start: var(--space-5);
  padding-inline-start: var(--space-2);
  border-inline-start: var(--line-thin) solid var(--color-border);
}
</style>
