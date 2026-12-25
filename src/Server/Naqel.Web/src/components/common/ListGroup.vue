<script setup lang="ts">
import { useId } from 'vue'

// Some of a list's rows under a heading of their own, such as the plugins of one category: an item of the list, whose
// rows are a list in it.
defineProps<{ title: string }>()
const heading = useId()
</script>

<template>
  <li class="list-group">
    <h2 :id="heading" class="list-group__heading">{{ title }}</h2>
    <ul class="list-group__rows" :aria-labelledby="heading">
      <slot />
    </ul>
  </li>
</template>

<style scoped>
.list-group + .list-group {
  border-top: var(--line-thin) solid var(--color-border);
}
.list-group__heading {
  padding: var(--space-2) var(--space-4);
  border-bottom: var(--line-thin) solid var(--color-border);
  background: var(--color-surface-strip);
  font-size: var(--text-sm);
  font-weight: var(--weight-semibold);
}
.list-group__rows {
  margin: 0;
  padding: 0;
  list-style: none;
}
</style>
