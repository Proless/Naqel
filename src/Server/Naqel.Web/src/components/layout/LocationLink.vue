<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRouter } from 'vue-router'
import { useCurrent } from '../../composables/useCurrent'
import { bytes } from '../../lib/format'
import { iconOf, spaceTaken, type LocationInfo, type LocationSpace } from '../../lib/locations'

// A location in the side bar, which leads to its files: its name, and how much room it has, in words and as how much of it
// is taken, where its storage can say
const props = defineProps<{ location: LocationInfo; space?: LocationSpace }>()
const router = useRouter()
const isCurrent = useCurrent()
const { t } = useI18n()
const to = computed(() => router.resolve({ name: 'location-files', params: { name: props.location.name } }).path)
const taken = computed(() => spaceTaken(props.space))
</script>

<template>
  <RouterLink :to="to" class="location" :aria-current="isCurrent(to) ? 'page' : undefined">
    <UIcon :name="iconOf(location)" class="location__icon" aria-hidden="true" />
    <span class="location__text">
      <bdi class="location__name">{{ location.name }}</bdi>
      <span v-if="!location.available" class="location__space">{{ t('locations.unavailable') }}</span>
      <span v-else-if="space?.available != null" class="location__space">{{ t('locations.space.free', { free: bytes(space.available) }) }}</span>
      <span v-if="location.available && taken !== null" class="location__taken" aria-hidden="true"><span :style="{ inlineSize: `${taken}%` }" /></span>
    </span>
  </RouterLink>
</template>

<style scoped>
.location {
  display: flex;
  gap: var(--space-3);
  padding: var(--space-2) var(--space-3);
  border: var(--line-thin) solid transparent;
  border-radius: var(--radius-md);
  color: var(--color-text-muted);
  transition: background-color var(--duration-fast) var(--ease-out);
}
.location:hover {
  background: color-mix(in srgb, var(--color-surface-raised) 55%, transparent);
}
.location:focus-visible {
  outline: var(--line-medium) solid var(--color-accent);
  outline-offset: var(--focus-offset);
}
.location[aria-current='page'] {
  border-color: var(--color-border);
  background: var(--color-surface-raised);
  box-shadow: var(--shadow-sm);
}
.location__icon {
  flex: none;
  margin-top: var(--space-px);
  font-size: var(--icon-lg);
}
.location[aria-current='page'] .location__icon {
  color: var(--color-accent-strong);
}
.location__text {
  display: flex;
  flex: 1;
  flex-wrap: wrap;
  align-items: baseline;
  justify-content: space-between;
  gap: var(--space-1) var(--space-2);
  min-width: 0;
}
.location__name {
  min-width: 0;
  color: var(--color-text);
  font-weight: var(--weight-medium);
  overflow-wrap: anywhere;
}
.location__space {
  font-size: var(--text-xs);
  white-space: nowrap;
}
.location__taken {
  display: flex;
  flex-basis: 100%;
  height: var(--progress-height-xs);
  overflow: hidden;
  border-radius: var(--progress-radius);
  background: var(--color-border);
}
.location__taken > span {
  background: var(--color-text-subtle);
}
</style>
