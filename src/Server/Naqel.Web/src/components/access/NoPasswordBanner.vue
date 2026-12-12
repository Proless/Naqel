<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { ref } from 'vue'
import SetPasswordDialog from './SetPasswordDialog.vue'

const { t } = useI18n()

// On every page while the server has no password; only setting one makes it go
const setting = ref(false)
</script>

<template>
  <UAlert
    color="warning"
    variant="subtle"
    icon="i-lucide-triangle-alert"
    orientation="horizontal"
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
</style>
