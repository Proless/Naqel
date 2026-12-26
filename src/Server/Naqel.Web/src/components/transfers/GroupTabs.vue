<script setup lang="ts">
import { useResizeObserver } from '@vueuse/core'
import { computed, useTemplateRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'
import { count } from '../../lib/format'
import { groups, groupLooks, type Group } from '../../lib/groups'

// The groups as links, above one shown by itself: back to all of them, or to another, each with how many it has
const props = defineProps<{ current: Group; counts: Record<Group, number> }>()
const route = useRoute()
const { t } = useI18n()
const overview = computed(() => {
  const { group: _, ...rest } = route.query
  return { query: rest }
})

// On a phone, where not all have room, the one that's shown is in sight, also when they get wider, as the font and the
// counts do once they're there
const nav = useTemplateRef<HTMLElement>('nav')
const tabs = computed(() => (nav.value ? ([...nav.value.children] as HTMLElement[]) : []))
const show = (): void => nav.value?.querySelector('[aria-current]')?.scrollIntoView({ block: 'nearest', inline: 'center' })
watch(() => props.current, show, { flush: 'post' })
useResizeObserver(tabs, show)
</script>

<template>
  <nav ref="nav" class="tabs" :aria-label="t('transfers.groups.label')" data-testid="groups">
    <RouterLink :to="overview" class="tabs__tab" :aria-current="undefined">{{ t('transfers.groups.overview') }}</RouterLink>
    <RouterLink v-for="group in groups" :key="group" :to="{ query: { ...route.query, group } }" class="tabs__tab" :aria-current="group === current ? 'page' : undefined">
      {{ t(`transfers.groups.${group}`) }}<span class="tabs__count" :class="`tabs__count--${groupLooks[group].tone ?? 'plain'}`">{{ count(counts[group]) }}</span>
    </RouterLink>
  </nav>
</template>

<style scoped>
.tabs {
  display: flex;
  gap: var(--space-1);
  margin-bottom: var(--space-4);
  padding: var(--space-1);
  overflow-x: auto;
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-lg);
  background: var(--color-surface-side);
}
.tabs__tab {
  display: inline-flex;
  flex: none;
  align-items: center;
  gap: var(--space-2);
  min-height: var(--control-lg);
  padding-inline: var(--space-4);
  border: var(--line-thin) solid transparent;
  border-radius: var(--radius-md);
  color: var(--color-text-muted);
  font-weight: var(--weight-medium);
}
.tabs__tab:hover {
  color: var(--color-text);
}
.tabs__tab[aria-current='page'] {
  border-color: var(--color-border);
  background: var(--color-surface-raised);
  box-shadow: var(--shadow-sm);
  color: var(--color-text);
  font-weight: var(--weight-semibold);
}
.tabs__tab:focus-visible {
  outline: var(--line-medium) solid var(--color-accent);
  outline-offset: calc(-1 * var(--focus-offset));
}
.tabs__count {
  min-width: var(--space-6);
  padding-inline: var(--space-2);
  border-radius: var(--radius-full);
  font-size: var(--text-xs);
  font-weight: var(--weight-semibold);
  line-height: var(--space-6);
  text-align: center;
}
.tabs__count--plain {
  background: var(--color-surface-muted);
  color: var(--color-text-muted);
}
.tabs__count--danger {
  background: var(--color-danger-soft);
  color: var(--color-danger);
}
.tabs__count--accent {
  background: var(--color-accent-soft);
  color: var(--color-accent-strong);
}
.tabs__count--info {
  background: var(--color-info-soft);
  color: var(--color-info);
}
</style>
