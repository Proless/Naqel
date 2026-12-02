<script setup lang="ts">
// A group of settings: its title and what it's about on the left, a card with its fields on the right, stacked on
// smaller screens
defineProps<{ title: string; description?: string; id?: string }>()
</script>

<template>
  <section class="section" :aria-labelledby="id ? `${id}-title` : undefined" :data-testid="id">
    <div class="section__about">
      <h2 :id="id ? `${id}-title` : undefined" class="section__title">{{ title }}</h2>
      <p v-if="description" class="section__description">{{ description }}</p>
    </div>
    <div class="section__card"><slot /></div>
  </section>
</template>

<style scoped>
.section {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 2fr);
  gap: var(--space-6);
  padding: var(--space-8) 0;
  border-top: 1px solid var(--color-border);
}
.section:first-of-type {
  padding-top: 0;
  border-top: none;
}
.section__title {
  font-size: var(--text-base);
  font-weight: var(--weight-semibold);
}
.section__description {
  margin-top: var(--space-1);
  color: var(--color-text-muted);
}
.section__card {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  padding: var(--space-6);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-lg);
  background: var(--color-bg);
}
@media (max-width: 1023px) {
  .section {
    grid-template-columns: minmax(0, 1fr);
    gap: var(--space-4);
  }
}
@media (max-width: 639px) {
  .section__card {
    padding: var(--space-4);
  }
}
</style>
