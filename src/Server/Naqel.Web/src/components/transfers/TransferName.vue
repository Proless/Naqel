<script setup lang="ts">
import { computed } from 'vue'
import { nameParts } from '../../lib/format'

// A transfer's name in its row, which opens its details. One too long for the row is shortened before its end, which has
// its extension, whichever way the UI is written.
const props = defineProps<{ name: string }>()
const emit = defineEmits<{ open: [] }>()
const parts = computed(() => nameParts(props.name))
</script>

<template>
  <span class="name"
    ><button type="button" class="name__button" dir="auto" :title="name" :aria-label="name" @click="emit('open')"><span class="name__start">{{ parts[0] }}</span><span v-if="parts[1]" class="name__end">{{ parts[1] }}</span></button></span
  >
</template>

<style scoped>
.name {
  display: flex;
  min-width: 0;
}
.name__button {
  display: flex;
  min-width: 0;
  padding: 0;
  border: 0;
  border-radius: var(--radius-sm);
  background: none;
  color: var(--color-text);
  font-weight: var(--weight-semibold);
  white-space: pre;
  cursor: pointer;
}
.name__start {
  overflow: hidden;
  min-width: 0;
  text-overflow: ellipsis;
}
.name__end {
  flex: none;
}
.name__button:hover {
  text-decoration: underline;
  text-decoration-color: var(--color-border-strong);
  text-underline-offset: var(--underline-offset);
}
.name__button:focus-visible {
  outline: var(--line-medium) solid var(--color-accent);
  outline-offset: calc(-1 * var(--focus-offset));
}
</style>
