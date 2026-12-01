<script setup lang="ts">
import { LogOut, Menu, Moon, Sun } from 'lucide-vue-next'
import { computed } from 'vue'
import BaseIconButton from '../ui/BaseIconButton.vue'
import AppLogo from './AppLogo.vue'
import { useTheme } from '../../composables/useTheme'
import { useLayout } from '../../composables/useLayout'
import { useServer } from '../../stores/server'
import { useDownloads } from '../../stores/downloads'
import { rate } from '../../lib/format'

const server = useServer()
const downloads = useDownloads()
const { isDark, toggle } = useTheme()
const { small, drawerOpen } = useLayout()

const connection = computed(() => {
  switch (server.status) {
    case 'live':
      return { tone: 'live', text: 'Connected' }
    case 'connecting':
      return { tone: 'connecting', text: 'Connecting…' }
    default:
      return { tone: 'offline', text: 'Reconnecting…' }
  }
})
const activity = computed(() => downloads.activity)
</script>

<template>
  <header class="header">
    <BaseIconButton v-if="small" label="Open the menu" @click="drawerOpen = true"><Menu /></BaseIconButton>
    <RouterLink to="/" class="header__brand">
      <AppLogo />
      <span class="header__name">Naqel</span>
      <span v-if="server.info" class="header__version tabular">{{ server.info.version.split('+')[0] }}</span>
    </RouterLink>
    <div class="header__status">
      <span v-if="activity.running > 0 && !small" class="header__activity tabular" data-testid="activity">
        {{ activity.running }} running<template v-if="activity.bytesPerSecond > 0">
          · <strong>{{ rate(activity.bytesPerSecond) }}</strong></template
        >
      </span>
      <span class="pill" :class="`pill--${connection.tone}`" role="status" data-testid="status">
        <span class="pill__dot" aria-hidden="true" />{{ connection.text }}
      </span>
      <BaseIconButton :label="isDark ? 'Switch to light mode' : 'Switch to dark mode'" data-testid="theme" @click="toggle()">
        <Sun v-if="isDark" /><Moon v-else />
      </BaseIconButton>
      <BaseIconButton v-if="server.access?.passwordSet" label="Sign out" @click="server.signOut()"><LogOut /></BaseIconButton>
    </div>
  </header>
</template>

<style scoped>
.header {
  position: sticky;
  top: 0;
  z-index: var(--z-sticky);
  display: flex;
  align-items: center;
  gap: var(--space-3);
  height: var(--header-height);
  padding: 0 var(--space-4);
  border-bottom: 1px solid var(--color-border);
  background: var(--color-bg);
}
.header__brand {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  border-radius: var(--radius-md);
}
.header__name {
  font-size: var(--text-lg);
  font-weight: var(--weight-semibold);
}
.header__version {
  padding: 2px var(--space-2);
  border-radius: var(--radius-full);
  background: var(--color-bg-muted);
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.header__status {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  margin-left: auto;
}
.header__activity {
  margin-right: var(--space-2);
  color: var(--color-text-muted);
}
.header__activity strong {
  color: var(--color-text);
  font-weight: var(--weight-semibold);
}
.pill {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  height: 26px;
  padding: 0 var(--space-3);
  border-radius: var(--radius-full);
  font-size: var(--text-xs);
  font-weight: var(--weight-medium);
  white-space: nowrap;
}
.pill__dot {
  width: 6px;
  height: 6px;
  border-radius: var(--radius-full);
  background: currentColor;
}
.pill--live {
  background: var(--color-success-soft);
  color: var(--color-success);
}
.pill--connecting {
  background: var(--color-bg-muted);
  color: var(--color-text-muted);
}
.pill--offline {
  background: var(--color-warning-soft);
  color: var(--color-warning);
}
.pill--offline .pill__dot {
  animation: blink 1.2s ease-in-out infinite;
}
@keyframes blink {
  50% {
    opacity: 0.3;
  }
}
@media (max-width: 639px) {
  .header__version {
    display: none;
  }
}
</style>
