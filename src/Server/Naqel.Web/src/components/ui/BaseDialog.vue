<script setup lang="ts">
import { X } from 'lucide-vue-next'
import { DialogClose, DialogContent, DialogDescription, DialogOverlay, DialogPortal, DialogRoot, DialogTitle } from 'reka-ui'

// A dialog for confirmations and short forms: focus stays inside, Esc closes it, and focus returns to what opened it
withDefaults(defineProps<{ title: string; description?: string; width?: 'confirm' | 'form' }>(), { width: 'confirm' })
const open = defineModel<boolean>('open', { default: false })
</script>

<template>
  <DialogRoot v-model:open="open">
    <DialogPortal>
      <DialogOverlay class="dialog-overlay" />
      <DialogContent class="dialog" :class="`dialog--${width}`">
        <header class="dialog__header">
          <DialogTitle class="dialog__title">{{ title }}</DialogTitle>
          <DialogClose class="dialog__close" aria-label="Close"><X aria-hidden="true" /></DialogClose>
        </header>
        <DialogDescription v-if="description" class="dialog__description">{{ description }}</DialogDescription>
        <slot />
      </DialogContent>
    </DialogPortal>
  </DialogRoot>
</template>

<style>
.dialog {
  position: fixed;
  top: 50%;
  left: 50%;
  z-index: var(--z-dialog);
  width: calc(100vw - 2 * var(--space-4));
  max-height: calc(100vh - 2 * var(--space-4));
  overflow: auto;
  padding: var(--space-6);
  border-radius: var(--radius-lg);
  background: var(--color-bg);
  box-shadow: var(--shadow-lg);
  transform: translate(-50%, -50%);
  animation: dialog-in var(--duration-slow) var(--ease-out);
}
.dialog--confirm {
  max-width: 440px;
}
.dialog--form {
  max-width: 560px;
}
.dialog__header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: var(--space-4);
}
.dialog__title {
  font-size: var(--text-lg);
  font-weight: var(--weight-semibold);
  line-height: var(--leading-tight);
}
.dialog__description {
  margin-top: var(--space-2);
  color: var(--color-text-muted);
}
.dialog__close {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: var(--control-sm);
  height: var(--control-sm);
  margin: calc(-1 * var(--space-1));
  border: 0;
  border-radius: var(--radius-md);
  background: transparent;
  color: var(--color-text-muted);
  cursor: pointer;
}
.dialog__close:hover {
  background: var(--color-bg-muted);
}
.dialog__close svg {
  width: 18px;
  height: 18px;
}
@keyframes dialog-in {
  from {
    opacity: 0;
    transform: translate(-50%, -48%) scale(0.98);
  }
}
</style>
