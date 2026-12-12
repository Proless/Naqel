<script setup lang="ts">
// A list on a raised sheet, its rows divided by lines: what a section manages, or the transfers. With a gutter, its
// rows have a column on their left for a number or a check box. A design decorates it as part-list (--gutter with a
// gutter), part-list__rows for its rows, skeleton or not, and part-list-row for each row.
defineProps<{ label: string; gutter?: boolean }>()
</script>

<template>
  <section class="part-list" :class="{ 'part-list--gutter': gutter }" :aria-label="label">
    <slot />
  </section>
</template>

<style scoped>
.part-list {
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-lg);
  background: var(--color-surface-raised);
  box-shadow: var(--shadow-md);
  overflow: hidden;
  transition: opacity var(--duration-base) var(--ease-out);
}
.part-list + .part-list {
  margin-top: var(--space-6);
}
.part-list :slotted(.part-list__rows) {
  margin: 0;
  padding: 0;
  list-style: none;
}
@media (max-width: 639px) {
  .part-list--gutter {
    --list-gutter-width: var(--list-gutter-width-sm);
  }
}
</style>
