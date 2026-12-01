<script setup lang="ts">
import type { Component } from 'vue'

// What a list shows when it has nothing: an icon, a headline, a sentence, and its main action
defineProps<{ icon: Component; title: string; text?: string }>()
</script>

<template>
  <div class="empty">
    <component :is="icon" class="empty__icon" aria-hidden="true" />
    <h2 class="empty__title">{{ title }}</h2>
    <p v-if="text" class="empty__text">{{ text }}</p>
    <slot />
  </div>
</template>

<style scoped>
.empty {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: var(--space-2);
  padding: var(--space-12) var(--space-6);
  text-align: center;
}
.empty__icon {
  width: 44px;
  height: 44px;
  margin-bottom: var(--space-2);
  color: var(--color-text-subtle);
  stroke-width: 1.5;
}
.empty__title {
  font-size: var(--text-lg);
  font-weight: var(--weight-semibold);
}
.empty__text {
  max-width: 420px;
  color: var(--color-text-muted);
}
</style>
