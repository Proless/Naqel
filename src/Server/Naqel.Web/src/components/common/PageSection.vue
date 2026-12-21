<script setup lang="ts">
// A part of a page, such as a group of settings: its title and what it's about, and below them a sheet with what it
// holds, beside them where the page has room, as where its settings have no menu. Parts a design draws: part-section, part-section-header, part-section-title,
// part-section-description and part-section-card.
// A section with nothing to hold but what its title says has no sheet (bare); the slot about is a line under it.
defineProps<{ title: string; description?: string; id?: string; bare?: boolean }>()
</script>

<template>
  <section class="section part-section" :aria-labelledby="id ? `${id}-title` : undefined" :data-testid="id">
    <div class="section__layout">
      <header class="section__header part-section-header">
        <h2 :id="id ? `${id}-title` : undefined" class="section__title part-section-title">{{ title }}</h2>
        <p v-if="description" class="section__description part-section-description">{{ description }}</p>
        <slot name="about" />
      </header>
      <div v-if="!bare" class="section__card part-section-card"><slot /></div>
    </div>
  </section>
</template>

<style scoped>
.section {
  container-type: inline-size;
}
.section__layout {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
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
@container (min-width: 900px) {
  .section__layout {
    grid-template-columns: var(--section-header-width) minmax(0, 1fr);
    gap: var(--space-8);
    align-items: start;
  }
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
