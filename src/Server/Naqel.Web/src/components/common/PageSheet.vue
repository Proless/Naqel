<script setup lang="ts">
import { useId } from 'vue'

// A raised sheet, which everything on a page stands on, such as a list or a group of settings: a strip with its title,
// how many it holds, what it's about and its actions, and below it what it holds, with room around it where that's
// not a list (padded). One the page's own title says enough about has a label for screen readers instead of a strip.
defineProps<{ title?: string; label?: string; description?: string; count?: number; padded?: boolean; id?: string }>()
const heading = useId()
</script>

<template>
  <section class="sheet" :aria-labelledby="title ? heading : undefined" :aria-label="title ? undefined : label" :data-testid="id">
    <header v-if="title" class="sheet__strip">
      <div class="sheet__text">
        <div class="sheet__heading">
          <h2 :id="heading" class="sheet__title headline">{{ title }}</h2>
          <span v-if="count !== undefined" class="sheet__count">{{ count }}</span>
        </div>
        <p v-if="description" class="sheet__description">{{ description }}</p>
      </div>
      <div v-if="$slots.actions" class="sheet__actions"><slot name="actions" /></div>
    </header>
    <div v-if="padded" class="sheet__body"><slot /></div>
    <slot v-else />
  </section>
</template>

<style scoped>
.sheet {
  overflow: hidden;
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-lg);
  background: var(--color-surface-raised);
  box-shadow: var(--shadow-md);
}
.sheet + .sheet {
  margin-top: var(--space-4);
}
.sheet__strip {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2) var(--space-4);
  min-height: var(--strip-height);
  padding: var(--space-2) var(--space-4);
  border-bottom: var(--line-thin) solid var(--color-border);
  background: var(--color-surface-strip);
}
.sheet__text {
  flex: 1;
  min-width: 0;
}
.sheet__heading {
  display: flex;
  align-items: center;
  gap: var(--space-2);
}
.sheet__title {
  font-size: var(--text-lg);
  overflow-wrap: anywhere;
}
.sheet__count {
  flex: none;
  min-width: var(--space-6);
  padding-inline: var(--space-2);
  border-radius: var(--radius-full);
  background: var(--color-surface-muted);
  color: var(--color-text-muted);
  font-size: var(--text-xs);
  font-weight: var(--weight-semibold);
  line-height: var(--space-6);
  text-align: center;
}
.sheet__description {
  margin-block: var(--space-0-5);
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.sheet__actions {
  display: flex;
  flex: none;
  align-items: center;
  gap: var(--space-2);
}
.sheet__body {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  padding: var(--space-5) var(--space-4);
}
</style>
