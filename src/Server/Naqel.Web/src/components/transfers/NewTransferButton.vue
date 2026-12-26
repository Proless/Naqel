<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useNewTransfer } from '../../stores/new-transfer'

// Starts a new transfer on a phone, always at hand above the sections at the bottom; the page ends with room for it
const draft = useNewTransfer()
const { t } = useI18n()
</script>

<template>
  <div class="new-button">
    <div class="new-button__bar">
      <AppButton size="xl" block icon="i-lucide-plus" data-testid="new-transfer" @click="draft.start()">{{ t('transfers.new') }}</AppButton>
    </div>
  </div>
</template>

<style scoped>
.new-button {
  height: calc(var(--control-lg) + var(--space-2));
}
.new-button__bar {
  position: fixed;
  inset-block-end: calc(var(--bar-height) + env(safe-area-inset-bottom));
  inset-inline: 0;
  /* One surface with the bar below it, without that one's line between them */
  z-index: calc(var(--z-sticky) + 1);
  padding: var(--space-2) var(--space-3) var(--space-1);
  border-top: var(--line-thin) solid var(--color-border);
  background: var(--color-surface-raised);
}
</style>
