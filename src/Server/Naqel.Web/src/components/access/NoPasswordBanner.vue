<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { ref } from 'vue'
import SetPasswordDialog from './SetPasswordDialog.vue'

const { t } = useI18n()

// On every page while the server has no password; only setting one makes it go
const setting = ref(false)
</script>

<template>
  <div class="no-password" data-testid="no-password">
    <UIcon name="i-lucide-shield-alert" class="no-password__icon" aria-hidden="true" />
    <p class="no-password__text">
      <strong>{{ t('access.banner.title') }}</strong> <span class="no-password__more">{{ t('access.banner.description') }}</span>
    </p>
    <AppButton kind="attention" @click="setting = true">{{ t('access.banner.set') }}</AppButton>
  </div>
  <SetPasswordDialog v-model:open="setting" />
</template>

<style scoped>
.no-password {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  margin-bottom: var(--space-4);
  padding-block: var(--space-2);
  padding-inline: var(--space-4) var(--space-2);
  border: var(--line-thin) solid var(--color-danger-border);
  border-radius: var(--radius-lg);
  background: var(--color-danger-strip);
}
.no-password__icon {
  flex: none;
  color: var(--color-danger);
  font-size: var(--icon-lg);
}
.no-password__text {
  flex: 1;
  min-width: 0;
}
.no-password__text strong {
  font-weight: var(--weight-semibold);
}
/* A strip across the top, above the page's header */
@media (max-width: 1023px) {
  .no-password {
    margin: calc(-1 * var(--space-5)) calc(-1 * var(--page-padding)) var(--space-5);
    padding-inline: var(--page-padding);
    border-width: 0 0 var(--line-thin);
    border-radius: 0;
    font-size: var(--text-sm);
  }
}
/* On every page, so no more than it takes on a phone */
@media (max-width: 639px) {
  .no-password__more {
    display: none;
  }
}
</style>
