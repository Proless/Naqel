<script setup lang="ts">
import { useI18n } from 'vue-i18n'

// Where a transfer goes from and to, such as files.example.net → nas / Backups; on a phone only where to
defineProps<{ from: string; to: string }>()
const { t } = useI18n()
</script>

<template>
  <span class="route">
    <span class="route__place route__place--from" dir="auto" :title="from">{{ from }}</span>
    <span class="route__arrow" role="img" :aria-label="t('transfers.row.to')"><UIcon name="i-lucide-arrow-right" class="rtl:-scale-x-100" aria-hidden="true" /></span>
    <span class="route__place" dir="auto" :title="to">{{ to }}</span>
  </span>
</template>

<style scoped>
.route {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  min-width: 0;
}
.route__place {
  overflow: hidden;
  min-width: 0;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.route__arrow {
  display: inline-flex;
  flex: none;
  font-size: var(--icon-sm);
}
@container sheet (max-width: 639px) {
  .route__place--from {
    display: none;
  }
}
</style>
