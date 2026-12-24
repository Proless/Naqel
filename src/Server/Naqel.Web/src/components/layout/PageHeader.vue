<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'

// A section's header: the side bar's group above it in small capitals, its title, what it holds below, its main action
// on the right, and a rule under all of it. A design decorates it as part-page-header, with part-page-header__overline
// for the group.
defineProps<{ title: string; subtitle?: string }>()
const route = useRoute()
const { t } = useI18n()
// The route's group is a key in the catalog, as its title is
const above = computed(() => typeof route.meta.group === 'string' ? t(route.meta.group) : null)
</script>

<template>
  <header class="part-page-header">
    <div class="part-page-header__text">
      <p v-if="above" class="part-page-header__overline caps">{{ above }}</p>
      <h1 class="part-page-header__title headline">{{ title }}</h1>
      <p v-if="subtitle" class="part-page-header__subtitle tabular">{{ subtitle }}</p>
    </div>
    <div class="part-page-header__actions"><slot /></div>
  </header>
</template>

<style scoped>
.part-page-header {
  display: flex;
  align-items: flex-end;
  justify-content: space-between;
  gap: var(--space-4);
  margin-bottom: var(--space-6);
  padding-bottom: var(--space-4);
  border-bottom: var(--line-thin) solid var(--color-border-strong);
}
.part-page-header__text {
  min-width: 0;
}
.part-page-header__overline {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  margin-bottom: var(--space-1);
  color: var(--color-accent-strong);
}
.part-page-header__title {
  font-size: var(--text-3xl);
  line-height: var(--leading-tight);
  overflow-wrap: anywhere;
}
.part-page-header__subtitle {
  margin-top: var(--space-1);
  color: var(--color-text-muted);
}
.part-page-header__actions {
  display: flex;
  flex: none;
  gap: var(--space-2);
}
@media (max-width: 639px) {
  /* Actions that don't fit beside the title go below it, and below each other */
  .part-page-header,
  .part-page-header__actions {
    flex-wrap: wrap;
  }
  .part-page-header__actions {
    flex: 0 1 auto;
  }
  .part-page-header__title {
    font-size: var(--text-2xl);
  }
}
</style>
