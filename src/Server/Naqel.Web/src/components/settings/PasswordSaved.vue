<script setup lang="ts">
import { useI18n } from 'vue-i18n'

// Says below a link of the settings that a password is kept for it, as the link itself comes without
const { t } = useI18n()
</script>

<template>
  <span class="saved" data-testid="password-saved"><UIcon name="i-lucide-key-round" class="shrink-0" aria-hidden="true" /> {{ t('settings.passwordSaved') }}</span>
</template>

<style scoped>
.saved {
  display: flex;
  align-items: center;
  gap: var(--space-1);
}
</style>
