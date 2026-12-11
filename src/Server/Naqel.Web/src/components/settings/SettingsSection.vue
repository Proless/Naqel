<script setup lang="ts">
// A group of settings as a chapter (ADR-0025): its number and title in Kufi, and what it's about, on the left; a sheet
// with its fields on the right; stacked on smaller screens. The chapters of a page number themselves.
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
  gap: var(--space-8);
  padding: var(--space-8) 0;
  border-top: 1px solid var(--color-border);
  counter-increment: chapter;
}
.section:first-of-type {
  padding-top: 0;
  border-top: none;
}
.section__about {
  position: relative;
}
/* The chapter's number, in copper figures above its title */
.section__about::before {
  content: counter(chapter, decimal-leading-zero);
  display: block;
  margin-bottom: var(--space-1);
  color: var(--color-accent-strong);
  font-family: var(--font-mono);
  font-stretch: var(--mono-stretch);
  font-size: var(--text-xs);
  font-weight: var(--weight-medium);
}
.section__title {
  font-family: var(--font-display);
  word-spacing: var(--display-word-spacing);
  font-size: var(--text-xl);
  font-weight: var(--weight-semibold);
  line-height: var(--leading-tight);
}
.section__description {
  margin-top: var(--space-2);
  color: var(--color-text-muted);
}
.section__card {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  padding: var(--space-6);
  border: 1px solid var(--color-border);
  border-top: 2px solid var(--color-text);
  border-radius: var(--radius-md);
  background: var(--color-bg);
  box-shadow: var(--shadow-md);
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
