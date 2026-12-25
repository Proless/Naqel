<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import StatusMarker from '../common/StatusMarker.vue'
import { useAppearance } from '../../composables/useAppearance'
import { useServer } from '../../stores/server'

// The connection, light or dark, and signing out: at the side bar's foot, and on a phone below the settings' menu
const server = useServer()
// Light or dark here changes it everywhere, as it's one of Naqel's settings
const { isDark, ready, toggle } = useAppearance()
const { t } = useI18n()

const connection = computed(() => {
  switch (server.status) {
    case 'live':
      return { tone: 'success' as const, text: t('header.connected'), busy: false }
    case 'connecting':
      return { tone: 'neutral' as const, text: t('header.connecting'), busy: true }
    default:
      return { tone: 'warning' as const, text: t('header.reconnecting'), busy: true }
  }
})
</script>

<template>
  <div class="status">
    <StatusMarker class="status__connection" :tone="connection.tone" :label="connection.text" :busy="connection.busy" role="status" data-testid="status" />
    <UTooltip :text="isDark ? t('header.toLight') : t('header.toDark')">
      <AppButton
        kind="quiet"
        :icon="isDark ? 'i-lucide-sun' : 'i-lucide-moon'"
        :aria-label="isDark ? t('header.toLight') : t('header.toDark')"
        data-testid="theme"
        :disabled="!ready"
        @click="toggle()"
      />
    </UTooltip>
    <UTooltip v-if="server.access?.passwordSet" :text="t('header.signOut')">
      <AppButton kind="quiet" icon="i-lucide-log-out" :ui="{ leadingIcon: 'rtl:-scale-x-100' }" :aria-label="t('header.signOut')" @click="server.signOut()" />
    </UTooltip>
  </div>
</template>

<style scoped>
.status {
  display: flex;
  align-items: center;
}
.status__connection {
  flex: 1;
  padding-inline-start: var(--space-4);
}
</style>
