<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import ListSheet from './ListSheet.vue'

// A list of things a section manages, such as locations or plugins, on a ListSheet, as the transfers are: skeleton
// rows until it's first listed, an error with a way to try again, or the rows, or what the empty slot shows when there
// are none
defineProps<{ label: string; loaded: boolean; count: number; error?: string | null }>()
const emit = defineEmits<{ retry: [] }>()
const { t } = useI18n()
</script>

<template>
  <ListSheet :label="label">
    <slot name="header" />
    <div v-if="error && !loaded" class="item-list__state">
      <UAlert
        color="error"
        variant="subtle"
        icon="i-lucide-circle-x"
        :title="t('common.listFailed', { what: label })"
        :description="error"
        :actions="[{ label: t('common.tryAgain'), color: 'neutral', variant: 'outline', onClick: () => emit('retry') }]"
      />
    </div>
    <div v-else-if="!loaded" class="part-list__rows" aria-busy="true" :aria-label="t('common.loading', { what: label })">
      <div v-for="row in 3" :key="row" class="item-list__skeleton">
        <USkeleton class="item-list__tile" />
        <div class="item-list__lines">
          <USkeleton class="h-3 w-1/3" />
          <USkeleton class="h-2.5 w-1/2" />
        </div>
      </div>
    </div>
    <ul v-else-if="count > 0" class="part-list__rows">
      <slot />
    </ul>
    <slot v-else name="empty" />
  </ListSheet>
</template>

<style scoped>
.item-list__state {
  padding: var(--space-4);
}
.item-list__skeleton {
  display: flex;
  align-items: center;
  gap: var(--space-4);
  height: var(--row-height);
  padding: 0 var(--space-4);
  border-bottom: var(--line-thin) solid var(--color-list-rule);
}
.item-list__tile {
  width: var(--tile-md);
  height: var(--tile-md);
  flex: none;
  clip-path: var(--marker-shape);
}
.item-list__lines {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: var(--space-2);
}
</style>
