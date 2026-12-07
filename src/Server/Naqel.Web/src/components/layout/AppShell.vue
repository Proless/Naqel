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
import { useEngines } from '../../stores/engines'
import { engineIcon } from '../../lib/facts'
import { matches } from '../../lib/jobs'
import { useServer } from '../../stores/server'

// The page around every section: a side bar of a fixed width with the sections (a drawer on smaller screens), a bar with what's running, the connection, the theme and signing out, and the section itself
const server = useServer()
const downloads = useDownloads()
const engines = useEngines()
void engines.load().catch(() => undefined)
const { isDark, toggle } = useTheme()
const desktop = useDesktop()
const route = useRoute()
const router = useRouter()
// Links another start of Naqel hands over open in New, on the transfers
watch(
  () => desktop.handedOver,
  (links) => {
    if (links && route.name !== 'transfers') void router.push('/transfers')
  },
)

// The sections in groups: the transfers, every engine's and each engine's, and managing the places they use, the plugins, the accounts and, on a
// server, who may use it; the settings and what Naqel is are at the foot
const sections = computed<NavigationMenuItem[][]>(() => {
  const counts = downloads.counts
  return [
    [
      { label: 'Main', type: 'label' },
      {
        label: 'Transfers',
        icon: 'i-lucide-arrow-down-up',
        to: '/transfers',
        exact: true,
        // How many are under way, pulsing while bytes move; the page filters them further
        badge: count(counts.active),
        chip: downloads.activity.transferring ? { color: 'primary', class: 'animate-pulse' } : undefined,
      },
      // A page for each engine, with how many of its transfers are under way (ADR-0024)
      ...engines.all.map((engine) => ({
        label: engine.title,
        icon: engineIcon(engine.name),
        to: `/transfers/${engine.name}`,
        badge: count(downloads.all.filter((job) => job.engine === engine.name && matches('active', job.state)).length),
      })),
    ],
    [
      { label: 'Management', type: 'label' },
      { label: 'Locations', icon: 'i-lucide-folder', to: '/locations' },
      { label: 'Plugins', icon: 'i-lucide-puzzle', to: '/plugins' },
      { label: 'Accounts', icon: 'i-lucide-user', to: '/accounts' },
      // The desktop's window has no password or keys
      ...(server.access?.desktop ? [] : [{ label: 'Access', icon: 'i-lucide-shield', to: '/access' }]),
    ],
  ]
})
/** A count beside a section: quiet, as text, unless it needs attention */
function count(value: number, color: 'neutral' | 'error' = 'neutral') {
  return { label: String(value), color, variant: color === 'neutral' ? ('ghost' as const) : ('soft' as const), class: 'tabular' }
}

const footer: NavigationMenuItem[] = [
  { label: 'Settings', icon: 'i-lucide-settings', to: '/settings' },
  { label: 'About', icon: 'i-lucide-info', to: '/about' },
]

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
  <UDashboardGroup unit="px" :persistent="false">
    <UDashboardSidebar
      id="sections"
      :resizable="false"
      :collapsible="false"
      :default-size="200"
      :min-size="200"
      :max-size="200"
      :ui="{ footer: 'border-t border-default flex-col items-stretch' }"
    >
      <template #header>
        <RouterLink to="/" class="brand">
          <span class="brand__logo" aria-hidden="true"><UIcon name="i-lucide-arrow-down-to-line" /></span>
          <span class="brand__name">Naqel</span>
        </RouterLink>
      </template>
      <template #default>
        <nav aria-label="Sections">
          <UNavigationMenu :items="sections" orientation="vertical" />
        </nav>
      </template>
      <template #footer>
        <nav aria-label="More">
          <UNavigationMenu :items="footer" orientation="vertical" />
        </nav>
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
