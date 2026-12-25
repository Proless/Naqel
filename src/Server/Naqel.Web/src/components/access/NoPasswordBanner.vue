<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { ref } from 'vue'
import SetPasswordDialog from './SetPasswordDialog.vue'
import { useWide } from '../../composables/useWide'

const { t } = useI18n()

// On every page while the server has no password; only setting one makes it go
const setting = ref(false)
const wide = useWide()
</script>

<template>
  <UAlert
    color="warning"
    variant="subtle"
    icon="i-lucide-triangle-alert"
    :orientation="wide ? 'horizontal' : 'vertical'"
    class="no-password"
    data-testid="no-password"
    :actions="[{ label: t('access.banner.set'), color: 'neutral', variant: 'outline', size: 'md', onClick: () => (setting = true) }]"
    :ui="{ title: 'text-(--color-text) font-semibold', description: 'text-(--color-text)', icon: 'text-(--color-warning-icon)' }"
  >
    <template #title>{{ t('access.banner.title') }}</template>
    <template #description>{{ t('access.banner.description') }}</template>
  </UAlert>
  <SetPasswordDialog v-model:open="setting" />
</template>

<style scoped>
.no-password {
  margin-bottom: var(--space-6);
}
/* A strip across the top, above the page's header */
@media (max-width: 1023px) {
  .no-password {
    width: auto;
    margin: calc(-1 * var(--space-5)) calc(-1 * var(--page-padding)) var(--space-5);
    padding-inline: var(--page-padding);
    border-radius: 0;
  }
}
</style>
