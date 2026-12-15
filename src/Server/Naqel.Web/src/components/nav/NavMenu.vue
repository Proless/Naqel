<script setup lang="ts">
import type { NavigationMenuItem } from '@nuxt/ui'
import { computed } from 'vue'
import type { NavGroup } from '../../lib/nav'

// A side bar's menu: sections in groups, under their labels, each with its count in one column. A design decorates
// it through its parts: part-nav-group for a label, part-nav-item for a section (--grouped under a label),
// part-nav-link for every section's link, and part-nav-count for a count.
const props = defineProps<{ groups: NavGroup[]; label: string }>()

const items = computed<NavigationMenuItem[][]>(() =>
  props.groups.map((group) => [
    ...(group.label ? [{ label: group.label, type: 'label' as const }] : []),
    ...group.items.map((item) => ({
      label: item.label,
      icon: item.icon,
      to: item.to,
      badge: item.count === undefined ? undefined : { label: String(item.count), color: 'neutral' as const, variant: 'ghost' as const, class: 'part-nav-count' },
      chip: item.busy ? { color: 'primary' as const, class: 'animate-pulse' } : undefined,
      class: group.label ? 'part-nav-item part-nav-item--grouped' : 'part-nav-item',
    })),
  ]),
)

const ui = { label: 'part-nav-group caps', link: 'part-nav-link', linkLeadingIcon: 'size-(--nav-icon)' }
</script>

<template>
  <nav :aria-label="label">
    <UNavigationMenu :items="items" orientation="vertical" highlight highlight-color="primary" :ui="ui" />
  </nav>
</template>

<style>
/*
 * Not scoped: Nuxt UI draws the links. A group's sections start a step in from its label; hover starts at the indent,
 * so what's left of it is the design's to draw on.
 */
.part-nav-group {
  padding-top: var(--space-2);
  color: var(--color-nav-muted);
  font-size: var(--text-2xs);
  font-weight: var(--weight-medium);
}
.part-nav-link {
  font-weight: var(--weight-regular);
  letter-spacing: var(--tracking-nav);
}
.part-nav-link[aria-current='page'] {
  font-weight: var(--weight-medium);
}
.part-nav-item {
  --nav-pad: calc(var(--spacing) * 2.5);
  --nav-icon: calc(var(--spacing) * 4.5);
  --nav-step: calc(var(--mark-lg) + var(--space-1));
  --nav-indent: 0px;
  padding-inline-start: calc(var(--nav-pad) + var(--nav-indent));
}
.part-nav-item::before {
  inset-inline-start: var(--nav-indent);
}
.part-nav-item--grouped {
  --nav-indent: var(--nav-step);
}
.part-nav-count {
  font-family: var(--font-numeric);
  font-stretch: var(--font-numeric-stretch);
  font-size: var(--text-2xs);
  font-variant-numeric: tabular-nums;
  color: var(--color-nav-muted);
}
</style>
