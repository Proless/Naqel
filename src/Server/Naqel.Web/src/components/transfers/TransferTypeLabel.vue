<script setup lang="ts">
// A transfer's type, an icon and its word, before what's said about it on the same line
defineProps<{ text: string; icon: string }>()
</script>

<template>
  <span class="type"><UIcon :name="icon" class="type__icon" aria-hidden="true" />{{ text }}</span>
</template>

<style scoped>
.type {
  display: inline-flex;
  flex: none;
  align-items: center;
  gap: var(--space-1-5);
  font-weight: var(--weight-semibold);
}
.type::after {
  align-self: center;
  height: var(--space-3);
  margin-inline-start: var(--space-0-5);
  border-inline-end: var(--line-thin) solid var(--color-border-strong);
  content: '';
}
.type__icon {
  font-size: var(--icon-sm);
}
@container sheet (max-width: 639px) {
  .type::after {
    display: none;
  }
}
</style>
