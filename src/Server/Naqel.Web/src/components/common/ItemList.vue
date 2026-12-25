<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import PageSheet from './PageSheet.vue'

// A list of things, such as locations or accounts, on a sheet, under its label where that's said (titled): skeleton
// rows until it's first listed, an error with a way to try again, or the rows, or what the empty slot shows when there
// are none
defineProps<{ label: string; titled?: boolean; loaded: boolean; count: number; error?: string | null }>()
const emit = defineEmits<{ retry: [] }>()
const { t } = useI18n()
</script>

<template>
  <PageSheet :label="label" :title="titled ? label : undefined" :count="loaded && count > 0 ? count : undefined">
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
    <div v-else-if="!loaded" aria-busy="true" :aria-label="t('common.loading', { what: label })">
      <div v-for="row in 3" :key="row" class="item-list__skeleton">
        <USkeleton class="item-list__tile" />
        <div class="item-list__lines">
          <USkeleton class="h-3 w-1/3" />
          <USkeleton class="h-2.5 w-1/2" />
        </div>
      </div>
    </div>
    <ul v-else-if="count > 0">
      <slot />
    </ul>
    <slot v-else name="empty" />
  </PageSheet>
</template>

<style scoped>
.item-list__state {
  padding: var(--space-4);
}
.item-list__skeleton {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  height: var(--row-height);
  margin-inline: var(--space-4);
}
.item-list__skeleton + .item-list__skeleton {
  border-top: var(--line-thin) solid var(--color-divider);
}
.item-list__tile {
  width: var(--tile-md);
  height: var(--tile-md);
  flex: none;
  border-radius: var(--radius-md);
}
.item-list__lines {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: var(--space-2);
}
</style>
