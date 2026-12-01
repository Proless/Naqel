<script setup lang="ts">
import BaseTooltip from './BaseTooltip.vue'

// A button with only an icon: its label is what screen readers say and what its tooltip shows
withDefaults(defineProps<{ label: string; size?: 'sm' | 'md'; disabled?: boolean; pressed?: boolean }>(), { size: 'md' })
// The tooltip renders no element of its own, so listeners and attributes such as @click go to the button
defineOptions({ inheritAttrs: false })
</script>

<template>
  <BaseTooltip :text="label" side="bottom">
    <button
      v-bind="$attrs"
      type="button"
      class="icon-btn"
      :class="`icon-btn--${size}`"
      :aria-label="label"
      :aria-pressed="pressed"
      :disabled="disabled"
    >
      <slot />
    </button>
  </BaseTooltip>
</template>

<style scoped>
.icon-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: var(--control-md);
  height: var(--control-md);
  flex: none;
  border: 0;
  border-radius: var(--radius-md);
  background: transparent;
  color: var(--color-text-muted);
  cursor: pointer;
  transition:
    background-color var(--duration-fast) var(--ease-out),
    color var(--duration-fast) var(--ease-out);
}
.icon-btn--sm {
  width: var(--control-sm);
  height: var(--control-sm);
}
.icon-btn:hover:not(:disabled) {
  background: var(--color-bg-muted);
  color: var(--color-text);
}
.icon-btn:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}
.icon-btn :deep(svg) {
  width: 18px;
  height: 18px;
}
</style>
