<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'
import AppLogo from './AppLogo.vue'

// A page's header: its title, a note beside it, such as a version, what it holds below, and its actions at the end. Below 1024px it's a bar at the top,
// with Naqel's mark before the title, or the way back to the page it belongs to (the route's meta.parent); a page no
// menu leads to has that way on any screen (parent.always).
defineProps<{ title: string; note?: string; subtitle?: string }>()
const { t } = useI18n()
const route = useRoute()
const back = computed(() => route.meta.parent)
</script>

<template>
  <header class="page-header">
    <AppButton
      v-if="back"
      kind="quiet"
      icon="i-lucide-arrow-left"
      :ui="{ leadingIcon: 'rtl:-scale-x-100' }"
      :to="back.to"
      :aria-label="t('common.backTo', { page: t(back.title) })"
      class="page-header__back"
      :class="{ 'page-header__back--always': back.always }"
    />
    <RouterLink v-else to="/" class="page-header__logo" :aria-label="t('app.name')"><AppLogo mark-only /></RouterLink>
    <div class="page-header__text" :class="{ 'page-header__text--long': subtitle }">
      <div class="page-header__heading">
        <h1 class="page-header__title headline">{{ title }}</h1>
        <span v-if="note" class="page-header__note">{{ note }}</span>
      </div>
      <p v-if="subtitle" class="page-header__subtitle">{{ subtitle }}</p>
    </div>
    <div v-if="$slots.default" class="page-header__actions"><slot /></div>
  </header>
</template>

<style scoped>
.page-header {
  display: flex;
  /* The actions go below a title they leave too little room */
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-3);
  min-height: var(--control-lg);
  margin-bottom: var(--space-4);
}
.page-header__logo,
.page-header__back:not(.page-header__back--always) {
  display: none;
}
.page-header__text {
  flex: 1 1 auto;
  min-width: 0;
}
.page-header__text--long {
  flex-basis: var(--title-min-width);
}
.page-header__heading {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  column-gap: var(--space-2);
}
.page-header__title {
  font-size: var(--text-2xl);
  overflow-wrap: anywhere;
}
.page-header__note,
.page-header__subtitle {
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.page-header__note {
  font-size: var(--text-xs);
}
.page-header__actions {
  display: flex;
  flex: 0 1 auto;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
}
@media (max-width: 1023px) {
  .page-header {
    margin: calc(-1 * var(--space-5)) calc(-1 * var(--page-padding)) var(--space-4);
    padding: var(--space-2) var(--page-padding);
    border-bottom: var(--line-thin) solid var(--color-border);
    background: var(--color-surface-raised);
  }
  .page-header__logo,
  .page-header__back:not(.page-header__back--always) {
    display: inline-flex;
  }
  .page-header__title {
    font-size: var(--text-xl);
  }
}
</style>
