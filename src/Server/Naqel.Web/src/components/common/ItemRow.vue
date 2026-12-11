<script setup lang="ts">
// One thing in an ItemList: a tile with its icon, its name with badges beside it, lines about it below, and what can
// be done with it on the right, which wraps below on a phone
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
  gap: var(--space-4);
  min-height: var(--row-height);
  padding: var(--space-3) var(--space-4);
  border-bottom: 1px solid var(--color-rule);
}
.item-row:last-child {
  border-bottom: none;
}
.item-row__tile {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 44px;
  height: 44px;
  flex: none;
  /* A khatam: the eight-pointed star of two squares, as in the wordmark */
  clip-path: var(--khatam);
  background: var(--color-accent-soft);
  color: var(--color-accent-strong);
  font-size: 18px;
}
.item-row--muted .item-row__tile {
  background: var(--color-bg-muted);
  color: var(--color-text-muted);
}
.item-row__main {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: var(--space-1);
  min-width: 0;
}
.item-row__head {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
}
.item-row__title {
  font-size: var(--text-base);
  font-weight: var(--weight-medium);
  overflow-wrap: anywhere;
}
.item-row__meta {
  display: flex;
  flex-direction: column;
  gap: 2px;
  color: var(--color-text-muted);
  font-size: var(--text-xs);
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
