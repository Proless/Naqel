<script setup lang="ts">
// One thing in a short list of the settings, such as a rule or an API key: what goes before its name (lead), its name,
// lines about it below, and what can be done with it at the end, below on a phone where there's little room
defineProps<{ title: string; muted?: boolean }>()
</script>

<template>
  <li class="small-row" :class="{ 'small-row--muted': muted }">
    <span v-if="$slots.lead" class="small-row__lead"><slot name="lead" /></span>
    <div class="small-row__text">
      <span class="small-row__title"><bdi>{{ title }}</bdi></span>
      <slot />
    </div>
    <div v-if="$slots.actions" class="small-row__actions"><slot name="actions" /></div>
  </li>
</template>

<style scoped>
.small-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-1) var(--space-3);
  min-height: var(--row-height-sm);
  margin-inline: var(--space-4);
  padding-block: var(--space-2);
}
.small-row + .small-row {
  border-top: var(--line-thin) solid var(--color-divider);
}
.small-row__lead {
  display: inline-flex;
  flex: none;
  align-items: center;
  justify-content: center;
  min-width: var(--icon-lg);
  color: var(--color-text-muted);
  font-size: var(--icon-md);
}
.small-row__text {
  display: flex;
  flex: 1 1 var(--rule-width);
  flex-direction: column;
  min-width: 0;
  color: var(--color-text-muted);
  font-size: var(--text-sm);
  overflow-wrap: anywhere;
}
.small-row__title {
  color: var(--color-text);
  font-size: var(--text-md);
  font-weight: var(--weight-medium);
}
.small-row--muted .small-row__title {
  color: var(--color-text-muted);
}
.small-row__actions {
  display: flex;
  margin-inline: auto calc(-1 * var(--space-2));
}
</style>
