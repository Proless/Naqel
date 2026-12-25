<template>
  <!-- What to transfer, beside where it goes and how, or above it where there's no room -->
  <div class="panes">
    <div class="pane"><slot name="what" /></div>
    <div class="pane"><slot name="how" /></div>
  </div>
</template>

<style scoped>
.panes {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: var(--space-4) var(--space-6);
}
.pane {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  min-width: 0;
}
@media (max-width: 639px) {
  .panes {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
