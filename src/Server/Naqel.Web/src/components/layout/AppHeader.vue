<script setup lang="ts">
import { computed } from 'vue'
import StatusMarker from '../common/StatusMarker.vue'
import Wordmark from './Wordmark.vue'
import { useAppearance } from '../../composables/useAppearance'
import { rate } from '../../lib/format'
import { useServer } from '../../stores/server'
import { useTransfers } from '../../stores/transfers'

// The bar above the page: on a phone, where the side bar is a drawer, the wordmark; then what's running and how fast,
// the connection, the theme and signing out. A design decorates it as part-header.
const server = useServer()
const transfers = useTransfers()
// Light or dark here changes it everywhere, as it's one of Naqel's settings
const { isDark, ready, toggle } = useAppearance()

const connection = computed(() => {
  switch (server.status) {
    case 'live':
      return { tone: 'success' as const, text: 'Connected', turning: false }
    case 'connecting':
      return { tone: 'neutral' as const, text: 'Connecting…', turning: false }
    default:
      return { tone: 'warning' as const, text: 'Reconnecting…', turning: true }
  }
})
</script>

<template>
  <UDashboardNavbar :ui="{ root: 'part-header', right: 'gap-1', title: 'part-header__title' }">
    <template #leading>
      <!-- Beside its heading, not in one -->
      <RouterLink to="/" class="part-header__brand" aria-label="Naqel"><Wordmark compact /></RouterLink>
    </template>
    <template #right>
      <span v-if="transfers.activity.running > 0" class="activity" data-testid="activity">
        <span class="activity__count tabular">{{ transfers.activity.running }}</span> running<template v-if="transfers.activity.bytesPerSecond > 0">
          · <span class="activity__rate numeric tabular">{{ rate(transfers.activity.bytesPerSecond) }}</span></template
        >
      </span>
      <StatusMarker
        class="connection"
        :tone="connection.tone"
        :label="connection.text"
        :turning="connection.turning"
        wordless="phone"
        role="status"
        data-testid="status"
      />
      <UTooltip :text="isDark ? 'Switch to light mode' : 'Switch to dark mode'">
        <AppButton
          kind="quiet"
          :icon="isDark ? 'i-lucide-sun' : 'i-lucide-moon'"
          :aria-label="isDark ? 'Switch to light mode' : 'Switch to dark mode'"
          data-testid="theme"
          :disabled="!ready"
          @click="toggle()"
        />
      </UTooltip>
      <UTooltip v-if="server.access?.passwordSet" text="Sign out">
        <AppButton kind="quiet" icon="i-lucide-log-out" aria-label="Sign out" @click="server.signOut()" />
      </UTooltip>
    </template>
  </UDashboardNavbar>
</template>

<style>
/* No bar of its own: a fine rule under it, and the page showing through. Not scoped: Nuxt UI draws the bar */
.part-header {
  border-bottom: var(--line-thin) solid var(--color-border);
  background: color-mix(in srgb, var(--color-surface-page) 88%, transparent);
  backdrop-filter: blur(var(--blur-backdrop));
}
</style>

<style scoped>
.part-header__brand {
  display: none;
}
.activity {
  display: inline-flex;
  align-items: baseline;
  gap: var(--space-2);
  margin-right: var(--space-3);
  color: var(--color-text-muted);
}
.activity__count {
  color: var(--color-text);
  font-family: var(--font-heading);
  font-size: var(--text-lg);
  line-height: 1;
}
.activity__rate {
  color: var(--color-accent-strong);
  font-weight: var(--weight-medium);
}
.connection {
  margin-right: var(--space-1);
}
@media (max-width: 1023px) {
  .part-header__brand {
    display: block;
  }
}
@media (max-width: 639px) {
  .activity {
    display: none;
  }
}
</style>
