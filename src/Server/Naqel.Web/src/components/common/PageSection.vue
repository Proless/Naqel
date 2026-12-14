<script setup lang="ts">
// A part of a page, such as a group of settings: its title and what it's about, and below them a sheet with what it
// holds, as wide as the page. Parts a design draws: part-section, part-section-header, part-section-title,
// part-section-description and part-section-card.
defineProps<{ title: string; description?: string; id?: string }>()
</script>

<template>
  <section class="section part-section" :aria-labelledby="id ? `${id}-title` : undefined" :data-testid="id">
    <header class="section__header part-section-header">
      <h2 :id="id ? `${id}-title` : undefined" class="section__title part-section-title">{{ title }}</h2>
      <p v-if="description" class="section__description part-section-description">{{ description }}</p>
    </header>
    <div class="section__card part-section-card"><slot /></div>
  </section>
</template>

<style scoped>
.section {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.section + .section {
  margin-top: var(--space-10);
}
.section__title {
  font-family: var(--font-section);
  word-spacing: var(--font-section-word-spacing);
  letter-spacing: var(--tracking-heading);
  font-size: var(--text-lg);
  font-weight: var(--weight-semibold);
  line-height: var(--leading-tight);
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
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-md);
  background: var(--color-surface-raised);
  box-shadow: var(--shadow-md);
}
@media (max-width: 639px) {
  .section + .section {
    margin-top: var(--space-8);
  }
  .section__card {
    padding: var(--space-4);
  }
}
</style>
