<script setup lang="ts">
import { ref } from 'vue'
import SetPasswordDialog from './SetPasswordDialog.vue'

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
    :actions="[{ label: 'Set password', color: 'neutral', variant: 'outline', size: 'md', onClick: () => (setting = true) }]"
    :ui="{ title: 'text-(--color-text) font-semibold', description: 'text-(--color-text)', icon: 'text-(--color-warning-icon)' }"
  >
    <template #title>This server has no password.</template>
    <template #description>
      Anyone who can reach it can use it. Set one before it can be reached from outside a network you trust.
    </template>
  </UAlert>
  <SetPasswordDialog v-model:open="setting" />
</template>

<style scoped>
.no-password {
  margin-bottom: var(--space-6);
}
</style>
