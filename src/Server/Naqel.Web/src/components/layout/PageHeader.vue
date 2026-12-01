<script setup lang="ts">
// A section's title on the left, its main action on the right
defineProps<{ title: string; subtitle?: string }>()
</script>

<template>
  <div class="page-header">
    <div>
      <h1 class="page-header__title">{{ title }}</h1>
      <p v-if="subtitle" class="page-header__subtitle tabular">{{ subtitle }}</p>
    </div>
    <div class="page-header__actions"><slot /></div>
  </div>
</template>

<style scoped>
.page-header {
  display: flex;
  align-items: flex-end;
  justify-content: space-between;
  gap: var(--space-4);
  margin-bottom: var(--space-6);
}
.page-header__title {
  font-size: var(--text-xl);
  font-weight: var(--weight-semibold);
  line-height: var(--leading-tight);
}
.page-header__subtitle {
  margin-top: var(--space-1);
  color: var(--color-text-muted);
}
.page-header__actions {
  display: flex;
  gap: var(--space-2);
}
</style>
