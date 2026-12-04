<script setup lang="ts">
import type { NavigationMenuItem } from '@nuxt/ui'
import { computed, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import NoPasswordBanner from '../access/NoPasswordBanner.vue'
import QuestionDialog from '../questions/QuestionDialog.vue'
import { useTheme } from '../../composables/useTheme'
import { rate } from '../../lib/format'
import { useDesktop } from '../../stores/desktop'
import { useDownloads } from '../../stores/downloads'
import { useServer } from '../../stores/server'

// The page around every section: a side bar with the desktop app's sections (folding to its icons, a drawer on
// smaller screens), a bar with what's running, the connection, the theme and signing out, and the section itself
const server = useServer()
const downloads = useDownloads()
const { isDark, toggle } = useTheme()
const desktop = useDesktop()
const route = useRoute()
const router = useRouter()
// Links another start of Naqel hands over open in New download, on the downloads
watch(
  () => desktop.handedOver,
  (links) => {
    if (links && route.name !== 'downloads') void router.push('/downloads/all')
  },
)

const sections = computed<NavigationMenuItem[][]>(() => {
  const counts = downloads.counts
  return [
    [
      { label: 'Downloads', type: 'label' },
      { label: 'All', icon: 'i-lucide-list', to: '/downloads/all', badge: count(counts.all) },
      {
        label: 'Active',
        icon: 'i-lucide-activity',
        to: '/downloads/active',
        badge: count(counts.active),
        chip: downloads.activity.transferring ? { color: 'primary', class: 'animate-pulse' } : undefined,
      },
      { label: 'Completed', icon: 'i-lucide-circle-check', to: '/downloads/completed', badge: count(counts.completed) },
      {
        label: 'Failed',
        icon: 'i-lucide-circle-x',
        to: '/downloads/failed',
        // Red only while something has failed
        badge: count(counts.failed, counts.failed > 0 ? 'error' : 'neutral'),
      },
    ],
    [
      { label: 'Manage', type: 'label' },
      { label: 'Locations', icon: 'i-lucide-folder', to: '/locations' },
      { label: 'Plugins', icon: 'i-lucide-puzzle', to: '/plugins' },
      { label: 'Accounts', icon: 'i-lucide-user', to: '/accounts' },
    ],
  ]
})
/** A count beside a section: quiet, as text, unless it needs attention */
function count(value: number, color: 'neutral' | 'error' = 'neutral') {
  return { label: String(value), color, variant: color === 'neutral' ? ('ghost' as const) : ('soft' as const), class: 'tabular' }
}

const footer: NavigationMenuItem[] = [{ label: 'Settings', icon: 'i-lucide-settings', to: '/settings' }]

const connection = computed(() => {
  switch (server.status) {
    case 'live':
      return { color: 'success' as const, text: 'Connected' }
    case 'connecting':
      return { color: 'neutral' as const, text: 'Connecting…' }
    default:
      return { color: 'warning' as const, text: 'Reconnecting…' }
  }
})
</script>

<template>
  <UDashboardGroup unit="px" storage="local" storage-key="naqel-layout">
    <UDashboardSidebar
      id="sections"
      collapsible
      :default-size="240"
      :min-size="240"
      :max-size="240"
      :collapsed-size="64"
      :ui="{ footer: 'border-t border-default flex-col items-stretch' }"
    >
      <template #header="{ collapsed }">
        <RouterLink to="/" class="brand">
          <span class="brand__logo" aria-hidden="true"><UIcon name="i-lucide-arrow-down-to-line" /></span>
          <template v-if="!collapsed">
            <span class="brand__name">Naqel</span>
            <span v-if="server.info" class="brand__version tabular">{{ server.info.version.split('+')[0] }}</span>
          </template>
        </RouterLink>
      </template>
      <template #default="{ collapsed }">
        <nav aria-label="Sections">
          <UNavigationMenu :collapsed="collapsed" :items="sections" orientation="vertical" tooltip />
        </nav>
      </template>
      <template #footer="{ collapsed }">
        <UNavigationMenu :collapsed="collapsed" :items="footer" orientation="vertical" tooltip />
        <UDashboardSidebarCollapse :label="collapsed ? undefined : 'Collapse'" variant="ghost" color="neutral" block class="justify-start" />
      </template>
    </UDashboardSidebar>

    <UDashboardPanel id="main">
      <template #header>
        <UDashboardNavbar :ui="{ right: 'gap-2' }">
          <template #right>
            <span v-if="downloads.activity.running > 0" class="activity tabular" data-testid="activity">
              {{ downloads.activity.running }} running<template v-if="downloads.activity.bytesPerSecond > 0">
                · <strong>{{ rate(downloads.activity.bytesPerSecond) }}</strong></template
              >
            </span>
            <UBadge :color="connection.color" variant="soft" class="rounded-full" role="status" data-testid="status">
              <span class="dot" aria-hidden="true" :class="{ 'animate-pulse': server.status === 'offline' }" />{{ connection.text }}
            </UBadge>
            <UTooltip :text="isDark ? 'Switch to light mode' : 'Switch to dark mode'">
              <UButton
                :icon="isDark ? 'i-lucide-sun' : 'i-lucide-moon'"
                color="neutral"
                variant="ghost"
                :aria-label="isDark ? 'Switch to light mode' : 'Switch to dark mode'"
                data-testid="theme"
                @click="toggle()"
              />
            </UTooltip>
            <UTooltip v-if="server.access?.passwordSet" text="Sign out">
              <UButton icon="i-lucide-log-out" color="neutral" variant="ghost" aria-label="Sign out" @click="server.signOut()" />
            </UTooltip>
          </template>
        </UDashboardNavbar>
      </template>
      <template #body>
        <div class="content" :class="{ 'content--offline': server.status === 'offline' }">
          <NoPasswordBanner v-if="server.access && !server.access.passwordSet && !server.access.desktop" />
          <slot />
        </div>
        <!-- A plugin's question, such as while signing in to an account, opens on whichever page is shown -->
        <QuestionDialog />
      </template>
    </UDashboardPanel>
  </UDashboardGroup>
</template>

<style scoped>
.brand {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  min-width: 0;
}
.brand__logo {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 32px;
  height: 32px;
  flex: none;
  border-radius: var(--radius-md);
  background: var(--color-accent);
  color: var(--color-accent-text);
  font-size: 18px;
}
.brand__name {
  font-size: var(--text-lg);
  font-weight: var(--weight-semibold);
}
.brand__version {
  padding: 2px var(--space-2);
  border-radius: var(--radius-full);
  background: var(--color-bg-muted);
  color: var(--color-text-muted);
  font-size: var(--text-xs);
  white-space: nowrap;
}
.activity {
  margin-right: var(--space-2);
  color: var(--color-text-muted);
}
.activity strong {
  color: var(--color-text);
  font-weight: var(--weight-semibold);
}
.dot {
  width: 6px;
  height: 6px;
  margin-right: 6px;
  border-radius: var(--radius-full);
  background: currentColor;
}
.content--offline :deep(.download-list) {
  opacity: 0.6;
}
@media (max-width: 639px) {
  .activity {
    display: none;
  }
}
</style>
