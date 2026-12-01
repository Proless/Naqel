<script setup lang="ts">
import { CircleAlert, CircleCheck, Info, TriangleAlert } from 'lucide-vue-next'
import { computed } from 'vue'

// An inline alert across the content, with what fixes it in its action slot
const props = defineProps<{ tone: 'info' | 'success' | 'warning' | 'danger' }>()
const icon = computed(() => ({ info: Info, success: CircleCheck, warning: TriangleAlert, danger: CircleAlert })[props.tone])
</script>

<template>
  <div class="banner" :class="`banner--${tone}`" :role="tone === 'danger' ? 'alert' : 'status'">
    <component :is="icon" class="banner__icon" aria-hidden="true" />
    <div class="banner__text"><slot /></div>
    <div class="banner__action"><slot name="action" /></div>
  </div>
</template>

<style scoped>
.banner {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  padding: var(--space-3) var(--space-4);
  border: 1px solid;
  border-radius: var(--radius-lg);
}
.banner__icon {
  width: 20px;
  height: 20px;
  flex: none;
}
.banner__text {
  flex: 1;
  min-width: 0;
}
.banner__action {
  flex: none;
}
.banner--warning {
  background: var(--color-warning-soft);
  border-color: var(--color-warning-border);
  color: var(--color-text);
}
.banner--warning .banner__icon {
  color: var(--color-warning-icon);
}
.banner--danger {
  background: var(--color-danger-soft);
  border-color: var(--color-danger);
}
.banner--danger .banner__icon {
  color: var(--color-danger);
}
.banner--info {
  background: var(--color-info-soft);
  border-color: var(--color-info);
}
.banner--info .banner__icon {
  color: var(--color-info);
}
.banner--success {
  background: var(--color-success-soft);
  border-color: var(--color-success);
}
.banner--success .banner__icon {
  color: var(--color-success);
}
@media (max-width: 639px) {
  .banner {
    flex-wrap: wrap;
  }
  .banner__action {
    width: 100%;
  }
}
</style>
