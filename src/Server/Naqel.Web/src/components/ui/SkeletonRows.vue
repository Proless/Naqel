<script setup lang="ts">
// Placeholders shaped like the download rows, while the first list loads
withDefaults(defineProps<{ count?: number }>(), { count: 4 })
</script>

<template>
  <div aria-busy="true" aria-label="Loading downloads">
    <div v-for="row in count" :key="row" class="skeleton-row">
      <span class="skeleton skeleton--tile" />
      <div class="skeleton-row__lines">
        <span class="skeleton skeleton--name" />
        <span class="skeleton skeleton--meta" />
        <span class="skeleton skeleton--bar" />
      </div>
    </div>
  </div>
</template>

<style scoped>
.skeleton-row {
  display: flex;
  align-items: center;
  gap: var(--space-4);
  height: var(--row-height);
  padding: 0 var(--space-4);
  border-bottom: 1px solid var(--color-border);
}
.skeleton-row__lines {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: var(--space-2);
}
.skeleton {
  display: block;
  border-radius: var(--radius-sm);
  background: var(--color-bg-muted);
  animation: pulse 1.4s ease-in-out infinite;
}
.skeleton--tile {
  width: 40px;
  height: 40px;
  flex: none;
  border-radius: var(--radius-md);
}
.skeleton--name {
  width: 40%;
  height: 12px;
}
.skeleton--meta {
  width: 60%;
  height: 10px;
}
.skeleton--bar {
  width: 100%;
  height: 6px;
}
@keyframes pulse {
  50% {
    opacity: 0.5;
  }
}
</style>
