<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'

// A section's masthead (ADR-0025): the side bar's group above it in small capitals, its title in Kufi, what it holds
// below, its main action on the right, and a ledger's double rule under all of it. An engine's page says it's one of
// the transfers.
const props = defineProps<{ title: string; subtitle?: string; overline?: string }>()
const route = useRoute()
const above = computed(() => props.overline ?? route.meta.group ?? null)
</script>

<template>
  <header class="masthead">
    <div class="masthead__text">
      <p v-if="above" class="masthead__overline caps">{{ above }}</p>
      <h1 class="masthead__title headline">{{ title }}</h1>
      <p v-if="subtitle" class="masthead__subtitle tabular">{{ subtitle }}</p>
    </div>
    <div class="masthead__actions"><slot /></div>
  </header>
</template>

<style scoped>
.masthead {
  display: flex;
  align-items: flex-end;
  justify-content: space-between;
  gap: var(--space-4);
  margin-bottom: var(--space-6);
  padding-bottom: var(--space-4);
  /* The double rule: a heavy line, a gap, a fine one */
  border-bottom: var(--line-thick) double var(--color-text);
}
.masthead__text {
  min-width: 0;
}
.masthead__overline {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  margin-bottom: var(--space-1);
  color: var(--color-accent-strong);
}
.masthead__overline::before {
  content: '';
  width: var(--rule-short);
  height: var(--line-thin);
  background: currentColor;
}
.masthead__title {
  font-size: var(--text-3xl);
  line-height: var(--leading-tight);
  overflow-wrap: anywhere;
}
.masthead__subtitle {
  margin-top: var(--space-1);
  color: var(--color-text-muted);
}
.masthead__actions {
  display: flex;
  flex: none;
  gap: var(--space-2);
}
@media (max-width: 639px) {
  .masthead__title {
    font-size: var(--text-2xl);
  }
}
</style>
