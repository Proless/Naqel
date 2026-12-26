<script setup lang="ts">
// One thing in a list: a tile with its icon, its name with badges beside it, lines about it below, what else there is to
// say (aside) and what can be done with it at the end, below on a phone where they don't fit beside it. One that leads
// somewhere (to, named for screen readers by toLabel) does so from anywhere on it that isn't a button, with an arrow at
// its end; among others that do, one that doesn't has null, which keeps the arrow's room.
defineProps<{ icon: string; title: string; muted?: boolean; to?: string | null; toLabel?: string }>()
</script>

<template>
  <li class="item-row" :class="{ 'item-row--muted': muted }">
    <span class="item-row__tile" aria-hidden="true"><UIcon :name="icon" /></span>
    <div class="item-row__main">
      <div class="item-row__head">
        <span class="item-row__title"><bdi>{{ title }}</bdi></span>
        <slot name="badges" />
      </div>
      <div class="item-row__meta"><slot /></div>
    </div>
    <div v-if="$slots.aside" class="item-row__aside"><slot name="aside" /></div>
    <div v-if="$slots.actions || to !== undefined" class="item-row__actions">
      <slot name="actions" />
      <RouterLink v-if="to" :to="to" class="item-row__go" :aria-label="toLabel"><UIcon name="i-lucide-chevron-right" class="rtl:-scale-x-100" aria-hidden="true" /></RouterLink>
      <span v-else-if="to === null" class="item-row__go" />
    </div>
  </li>
</template>

<style scoped>
.item-row {
  position: relative;
  display: flex;
  align-items: center;
  gap: var(--space-3);
  min-height: var(--row-height);
  margin-inline: var(--space-4);
  padding-block: var(--space-3);
}
.item-row + .item-row {
  border-top: var(--line-thin) solid var(--color-divider);
}
.item-row__tile {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: var(--tile-md);
  height: var(--tile-md);
  flex: none;
  align-self: flex-start;
  border-radius: var(--radius-md);
  background: var(--color-accent-soft);
  color: var(--color-accent-strong);
  font-size: var(--icon-lg);
}
.item-row--muted .item-row__tile {
  background: var(--color-surface-muted);
  color: var(--color-text-muted);
}
.item-row__main {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: var(--space-0-5);
  min-width: 0;
}
.item-row__head {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-0-5) var(--space-2);
}
.item-row__title {
  font-size: var(--text-base);
  font-weight: var(--weight-semibold);
  overflow-wrap: anywhere;
}
.item-row--muted .item-row__title {
  color: var(--color-text-muted);
}
.item-row__meta {
  display: flex;
  flex-direction: column;
  color: var(--color-text-muted);
  font-size: var(--text-sm);
  overflow-wrap: anywhere;
}
.item-row__aside {
  flex: none;
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.item-row__actions {
  display: flex;
  flex: none;
  align-items: center;
  gap: var(--space-2);
}
.item-row__go {
  display: inline-flex;
  flex: none;
  align-items: center;
  justify-content: center;
  width: var(--space-6);
  height: var(--control-md);
  color: var(--color-text-muted);
  font-size: var(--icon-lg);
}
/* It leads there from anywhere on the row, below what can be pressed there */
.item-row__go[href]::after {
  position: absolute;
  inset-block: 0;
  inset-inline: calc(-1 * var(--space-4));
  content: '';
  transition: background-color var(--duration-fast) var(--ease-out);
}
.item-row__go[href]:hover::after {
  background: color-mix(in srgb, var(--color-text) 4%, transparent);
}
.item-row__go:focus-visible {
  outline: none;
}
.item-row__go:focus-visible::after {
  outline: var(--line-medium) solid var(--color-accent);
  outline-offset: calc(-1 * var(--space-1));
}
.item-row__actions > :deep(:not(.item-row__go)) {
  position: relative;
  z-index: 1;
}
@media (max-width: 639px) {
  .item-row {
    flex-wrap: wrap;
  }
  /* As wide as its text, so what's beside it stays there where the text is short */
  .item-row__main {
    flex-basis: auto;
    max-width: calc(100% - var(--tile-md) - var(--space-3));
  }
  .item-row__main:has(+ .item-row__aside) {
    flex-basis: calc(100% - var(--tile-md) - var(--space-3));
  }
  .item-row__aside {
    flex: 1;
    min-width: 0;
    margin-inline-start: calc(var(--tile-md) + var(--space-3));
  }
  .item-row__actions {
    margin-inline-start: auto;
  }
}
</style>
