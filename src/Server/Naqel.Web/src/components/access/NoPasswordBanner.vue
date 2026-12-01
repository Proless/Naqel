<script setup lang="ts">
import { ref } from 'vue'
import BaseBanner from '../ui/BaseBanner.vue'
import BaseButton from '../ui/BaseButton.vue'
import SetPasswordDialog from './SetPasswordDialog.vue'

// On every page while the server has no password; only setting one makes it go
const setting = ref(false)
</script>

<template>
  <BaseBanner tone="warning" class="no-password" data-testid="no-password">
    <strong>This server has no password.</strong> Anyone who can reach it can use it. Set one before it can be reached from
    outside a network you trust.
    <template #action>
      <BaseButton size="sm" @click="setting = true">Set password</BaseButton>
    </template>
  </BaseBanner>
  <SetPasswordDialog v-model:open="setting" />
</template>

<style scoped>
.no-password {
  margin-bottom: var(--space-6);
}
</style>
