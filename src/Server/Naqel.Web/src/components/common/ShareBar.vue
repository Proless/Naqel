<script setup lang="ts">
// How much of something is taken, such as a location's room, from 0 to 100, as a bar beside its words; nothing where
// that isn't known
defineProps<{ share?: number | null }>()
</script>

<template>
  <span v-if="share != null" class="taken" aria-hidden="true"><span :style="{ inlineSize: `${share}%` }" /></span>
</template>

<style scoped>
.taken {
  display: flex;
  width: 100%;
  height: var(--progress-height-xs);
  overflow: hidden;
  border-radius: var(--progress-radius);
  background: var(--color-border);
}
.taken > span {
  background: var(--color-text-subtle);
}
</style>
