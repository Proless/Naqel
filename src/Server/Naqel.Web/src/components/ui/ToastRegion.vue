<script setup lang="ts">
import { CircleCheck, CircleX, Info, X } from 'lucide-vue-next'
import { ToastAction, ToastClose, ToastDescription, ToastProvider, ToastRoot, ToastTitle, ToastViewport } from 'reka-ui'
import { useToasts } from '../../composables/useToasts'

// Toasts at the bottom right, at the bottom on phones; errors stay until dismissed, the rest go after 5 s, paused on hover
const { toasts, dismiss } = useToasts()
const icons = { success: CircleCheck, danger: CircleX, info: Info }
</script>

<template>
  <ToastProvider swipe-direction="right" :duration="5000" label="Notification">
    <ToastRoot
      v-for="toast in toasts"
      :key="toast.id"
      class="toast"
      :class="`toast--${toast.tone}`"
      :type="toast.tone === 'danger' ? 'foreground' : 'background'"
      :duration="toast.tone === 'danger' ? Infinity : undefined"
      @update:open="(open: boolean) => !open && dismiss(toast.id)"
    >
      <component :is="icons[toast.tone]" class="toast__icon" aria-hidden="true" />
      <div class="toast__text">
        <ToastTitle class="toast__title">{{ toast.title }}</ToastTitle>
        <ToastDescription v-if="toast.description" class="toast__description">{{ toast.description }}</ToastDescription>
      </div>
      <ToastAction v-if="toast.action" class="toast__action" :alt-text="toast.action.label" @click="toast.action.run()">
        {{ toast.action.label }}
      </ToastAction>
      <ToastClose class="toast__close" aria-label="Dismiss"><X aria-hidden="true" /></ToastClose>
    </ToastRoot>
    <ToastViewport class="toast-viewport" />
  </ToastProvider>
</template>

<style>
.toast-viewport {
  position: fixed;
  right: var(--space-6);
  bottom: var(--space-6);
  z-index: var(--z-toast);
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
  width: 400px;
  max-width: calc(100vw - 2 * var(--space-4));
  margin: 0;
  padding: 0;
  list-style: none;
  outline: none;
}
.toast {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  padding: var(--space-3) var(--space-4);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-lg);
  background: var(--color-bg);
  box-shadow: var(--shadow-lg);
  animation: toast-in var(--duration-base) var(--ease-out);
}
.toast[data-state='closed'] {
  animation: toast-out var(--duration-base) var(--ease-out);
}
.toast__icon {
  width: 20px;
  height: 20px;
  flex: none;
}
.toast--success .toast__icon {
  color: var(--color-success);
}
.toast--danger .toast__icon {
  color: var(--color-danger);
}
.toast--info .toast__icon {
  color: var(--color-info);
}
.toast__text {
  flex: 1;
  min-width: 0;
}
.toast__title {
  font-weight: var(--weight-medium);
  overflow-wrap: anywhere;
}
.toast__description {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
  overflow-wrap: anywhere;
}
.toast__action {
  flex: none;
  height: var(--control-sm);
  padding: 0 var(--space-2);
  border: 0;
  border-radius: var(--radius-md);
  background: transparent;
  color: var(--color-accent-strong);
  font-weight: var(--weight-semibold);
  cursor: pointer;
}
.toast__action:hover {
  background: var(--color-accent-soft);
}
.toast__close {
  display: inline-flex;
  flex: none;
  padding: var(--space-1);
  border: 0;
  border-radius: var(--radius-sm);
  background: transparent;
  color: var(--color-text-subtle);
  cursor: pointer;
}
.toast__close svg {
  width: 16px;
  height: 16px;
}
@keyframes toast-in {
  from {
    opacity: 0;
    transform: translateY(8px);
  }
}
@keyframes toast-out {
  to {
    opacity: 0;
    transform: translateX(16px);
  }
}
@media (max-width: 639px) {
  .toast-viewport {
    right: 50%;
    bottom: var(--space-4);
    transform: translateX(50%);
  }
}
</style>
