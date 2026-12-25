<script setup lang="ts">
// One thing in a list: a tile with its icon, its name with badges beside it, lines about it below, and what can be done
// with it at the end, which wraps below on a phone
defineProps<{ icon: string; title: string; muted?: boolean }>()
</script>

<template>
  <li class="item-row" :class="{ 'item-row--muted': muted }">
    <span class="item-row__tile" aria-hidden="true"><UIcon :name="icon" /></span>
    <div class="item-row__main">
      <div class="item-row__head">
        <span class="item-row__title">{{ title }}</span>
        <slot name="badges" />
      </div>
      <div class="item-row__meta"><slot /></div>
    </div>
    <div v-if="$slots.actions" class="item-row__actions"><slot name="actions" /></div>
  </li>
</template>

<style scoped>
.item-row {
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
.item-row__actions {
  display: flex;
  flex: none;
  align-items: center;
  gap: var(--space-2);
}
@media (max-width: 639px) {
  .item-row {
    flex-wrap: wrap;
  }
  .item-row__actions {
    width: 100%;
    justify-content: flex-end;
  }
}
</style>
