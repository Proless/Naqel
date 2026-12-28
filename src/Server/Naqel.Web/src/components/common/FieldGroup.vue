<script setup lang="ts">
import { provideFieldLayout } from '../../lib/field-layout'

// Fields laid out together, rather than each below the last: as rows, a label and what it's about beside its control, for
// a page's settings; or as a grid of two, for a dialog's. A field is marked class="field", and one that takes half the
// grid field--half too (wideFields says which); anything else, such as a button or an error, takes the whole width.
// Where there's no room, they're one below another.
const props = defineProps<{ layout: 'rows' | 'grid' }>()
provideFieldLayout(props.layout)
</script>

<template>
  <div class="fields">
    <div class="fields__items" :class="[`fields__items--${layout}`, { 'fields-beside': layout === 'grid' }]"><slot /></div>
  </div>
</template>

<style scoped>
.fields {
  container-type: inline-size;
}
.fields__items {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: var(--space-4);
}
@container (min-width: 420px) {
  .fields__items--grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
    align-items: start;
  }
  .fields__items--grid > :deep(*) {
    grid-column: 1 / -1;
  }
  .fields__items--grid > :deep(.field--half) {
    grid-column: auto;
  }
}
@container (min-width: 520px) {
  .fields__items--rows {
    gap: var(--space-3);
  }
  /* A field is its label's part (wrapper) and its control's, a switch's in the other order */
  .fields__items--rows > :deep(.field) {
    display: grid;
    grid-template-columns: minmax(0, 2fr) minmax(0, 3fr);
    column-gap: var(--space-6);
    align-items: start;
  }
  .fields__items--rows > :deep(.field + .field) {
    padding-top: var(--space-3);
    border-top: var(--line-thin) solid var(--color-divider);
  }
  .fields__items--rows > :deep(.field > *) {
    grid-column: 2;
    grid-row: 1;
    margin: 0;
  }
  .fields__items--rows > :deep(.field > [data-slot='wrapper']) {
    grid-column: 1;
    padding-top: var(--space-1-5);
  }
  .fields__items--rows > :deep(.field > [data-slot='container']) {
    padding-top: var(--space-1-5);
  }
}
</style>
