<script setup lang="ts">
import { useId } from 'vue'
import { count as countText } from '../../lib/format'

// A raised sheet, which everything on a page stands on, such as a list or a group of settings: a strip with its title,
// how many it holds, what it's about and its actions, and below it what it holds, with room around it where that's
// not a list (padded). One the page's own title says enough about has a label for screen readers instead of a strip. A
// strip can have an icon, and be in the colour of what's below it: danger, what needs the user, accent, what's moving,
// or info, what waits.
defineProps<{ title?: string; label?: string; description?: string; count?: number; icon?: string; tone?: 'danger' | 'accent' | 'info'; padded?: boolean; id?: string }>()
const heading = useId()
</script>

<template>
  <section class="sheet" :class="tone && `sheet--${tone}`" :aria-labelledby="title ? heading : undefined" :aria-label="title ? undefined : label" :data-testid="id">
    <header v-if="title" class="sheet__strip">
      <span v-if="icon" class="sheet__tile" aria-hidden="true"><UIcon :name="icon" /></span>
      <div class="sheet__text" :class="{ 'sheet__text--long': description }">
        <div class="sheet__heading">
          <h2 :id="heading" class="sheet__title headline">{{ title }}</h2>
          <span v-if="count !== undefined" class="sheet__count">{{ countText(count) }}</span>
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
  --sheet-border: var(--color-border);
  --sheet-strip: var(--color-surface-strip);
  --sheet-mark: var(--color-surface-muted);
  --sheet-on-mark: var(--color-text-muted);

  /* What's on it fits its width rather than the window's: @container sheet (…) */
  container: sheet / inline-size;
  /* Clipped rather than hidden, so what's sticky on it stays in the window */
  overflow: clip;
  border: var(--line-thin) solid var(--sheet-border);
  border-radius: var(--radius-lg);
  background: var(--color-surface-raised);
  box-shadow: var(--shadow-md);
}
.sheet + .sheet {
  margin-top: var(--space-4);
}
.sheet--danger {
  --sheet-border: var(--color-danger-border);
  --sheet-strip: var(--color-danger-strip);
  --sheet-mark: var(--color-danger-soft);
  --sheet-on-mark: var(--color-danger);
}
.sheet--accent {
  --sheet-strip: var(--color-accent-strip);
  --sheet-mark: var(--color-accent-soft);
  --sheet-on-mark: var(--color-accent-strong);
}
.sheet--info {
  --sheet-strip: var(--color-info-strip);
  --sheet-mark: var(--color-info-soft);
  --sheet-on-mark: var(--color-info);
}
.sheet__strip {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2) var(--space-4);
  min-height: var(--strip-height);
  padding: var(--space-2) var(--space-4);
  border-bottom: var(--line-thin) solid var(--sheet-border);
  background: var(--sheet-strip);
}
.sheet__tile {
  display: inline-flex;
  flex: none;
  align-items: center;
  justify-content: center;
  width: var(--tile-sm);
  height: var(--tile-sm);
  margin-inline-end: calc(-1 * var(--space-1));
  border-radius: var(--radius-sm);
  background: var(--sheet-mark);
  color: var(--sheet-on-mark);
  font-size: var(--icon-md);
}
/* The actions go below a title they leave too little room */
.sheet__text {
  flex: 1 1 auto;
  min-width: 0;
}
.sheet__text--long {
  flex-basis: var(--title-min-width);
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
  background: var(--sheet-mark);
  color: var(--sheet-on-mark);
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
@container sheet (max-width: 639px) {
  .sheet__strip {
    column-gap: var(--space-2);
  }
  .sheet__tile {
    margin-inline-end: 0;
  }
  /* What it's about has the whole width, below the title and the actions */
  .sheet__text--long {
    display: contents;
  }
  .sheet__text--long .sheet__heading {
    flex: 1 1 auto;
    min-width: 0;
  }
  .sheet__description {
    flex-basis: 100%;
    order: 1;
  }
}
.sheet__body {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  padding: var(--space-5) var(--space-4);
}
</style>
