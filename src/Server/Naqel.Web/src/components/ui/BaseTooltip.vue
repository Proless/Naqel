<script setup lang="ts">
import { TooltipArrow, TooltipContent, TooltipPortal, TooltipRoot, TooltipTrigger } from 'reka-ui'

// A short hint on hover or focus; never the only place something important is said
defineProps<{ text: string; side?: 'top' | 'bottom' | 'left' | 'right' }>()
</script>

<template>
  <TooltipRoot>
    <TooltipTrigger as-child>
      <slot />
    </TooltipTrigger>
    <TooltipPortal>
      <TooltipContent class="tooltip" :side="side ?? 'top'" :side-offset="6" :collision-padding="8">
        {{ text }}
        <TooltipArrow class="tooltip__arrow" :width="10" :height="5" />
      </TooltipContent>
    </TooltipPortal>
  </TooltipRoot>
</template>

<style>
.tooltip {
  z-index: var(--z-dropdown);
  max-width: 360px;
  padding: var(--space-1) var(--space-2);
  border-radius: var(--radius-sm);
  background: var(--color-tooltip-bg);
  color: var(--color-tooltip-text);
  font-size: var(--text-xs);
  line-height: var(--leading-normal);
  overflow-wrap: anywhere;
  box-shadow: var(--shadow-md);
}
.tooltip__arrow {
  fill: var(--color-tooltip-bg);
}
</style>
