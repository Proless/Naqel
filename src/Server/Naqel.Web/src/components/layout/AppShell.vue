<script setup lang="ts">
import type { NavigationMenuItem } from '@nuxt/ui'
import { computed, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import NoPasswordBanner from '../access/NoPasswordBanner.vue'
import QuestionDialog from '../questions/QuestionDialog.vue'
import Wordmark from './Wordmark.vue'
import { useTheme } from '../../composables/useTheme'
import { rate } from '../../lib/format'
import { useDesktop } from '../../stores/desktop'
import { useTransfers } from '../../stores/transfers'
import { useEngines } from '../../stores/engines'
import { engineIcon } from '../../lib/facts'
import { matches } from '../../lib/jobs'
import { useServer } from '../../stores/server'

// The page around every section (ADR-0025): the spine, a lapis side bar of a fixed width with the wordmark and the
// sections over an ornament pattern (a drawer on smaller screens); a running head with what's running, the connection, the
// theme and signing out; and the section itself on parchment, which settles in as it opens
const server = useServer()
const transfers = useTransfers()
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
  const counts = transfers.counts
  return [
    [
      { label: 'Main', type: 'label' },
      {
        label: 'Transfers',
        icon: 'i-lucide-arrow-down-up',
        to: '/transfers',
        exact: true,
        // How many are under way, glowing while bytes move; the page filters them further
        badge: count(counts.active),
        chip: transfers.activity.transferring ? { color: 'primary', class: 'animate-pulse' } : undefined,
        class: engines.all.length > 0 ? 'spine__parent' : undefined,
      },
      // A page for each engine, hung from the overview, with how many of its transfers are under way (ADR-0024)
      ...engines.all.map((engine) => ({
        label: engine.title,
        icon: engineIcon(engine.name),
        to: `/transfers/${engine.name}`,
        class: 'spine__engine',
        badge: count(transfers.all.filter((job) => job.engine === engine.name && matches('active', job.state)).length),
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
/** A count beside a section: quiet, in figures, unless it needs attention */
function count(value: number, color: 'neutral' | 'error' = 'neutral') {
  return { label: String(value), color, variant: color === 'neutral' ? ('ghost' as const) : ('soft' as const), class: 'spine__count' }
}

const footer: NavigationMenuItem[] = [
  { label: 'Settings', icon: 'i-lucide-settings', to: '/settings' },
  { label: 'About', icon: 'i-lucide-info', to: '/about' },
]

// The spine's menus: small capitals for the groups, a copper rule beside the section shown
const menuUi = {
  label: 'spine__group caps',
  link: 'spine__link',
  linkLeadingIcon: 'size-4.5',
}

// The sections hang from their group's label, the settings and About at the foot from nothing
const sectionsUi = { ...menuUi, link: 'spine__link spine__item' }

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
</script>

<template>
  <UDashboardGroup unit="px" :persistent="false">
    <UDashboardSidebar
      id="sections"
      :resizable="false"
      :collapsible="false"
      :default-size="224"
      :min-size="224"
      :max-size="224"
      :ui="{
        root: 'spine border-e-0',
        content: 'spine',
        header: 'h-auto px-5 pt-6 pb-4',
        body: 'px-3 gap-5',
        footer: 'spine__footer flex-col items-stretch px-3 py-3',
      }"
    >
      <template #header>
        <RouterLink to="/" class="spine__brand" aria-label="Naqel">
          <Wordmark />
        </RouterLink>
      </template>
      <template #default>
        <div class="spine__pattern" aria-hidden="true"><div class="ornament" /></div>
        <nav aria-label="Sections">
          <UNavigationMenu :items="sections" orientation="vertical" highlight highlight-color="primary" :ui="sectionsUi" />
        </nav>
      </template>
      <template #footer>
        <nav aria-label="More">
          <UNavigationMenu :items="footer" orientation="vertical" highlight highlight-color="primary" :ui="menuUi" />
        </nav>
      </template>
    </UDashboardSidebar>

    <UDashboardPanel id="main" :ui="{ root: 'folio', body: 'folio__body' }">
      <template #header>
        <UDashboardNavbar :ui="{ root: 'running-head', right: 'gap-1', title: 'running-head__title' }">
          <template #leading>
            <!-- On a phone, where the spine is a drawer, the wordmark heads the page; beside its heading, not in one -->
            <RouterLink to="/" class="running-head__brand" aria-label="Naqel"><Wordmark compact /></RouterLink>
          </template>
          <template #right>
            <span v-if="transfers.activity.running > 0" class="activity" data-testid="activity">
              <span class="activity__count tabular">{{ transfers.activity.running }}</span> running<template v-if="transfers.activity.bytesPerSecond > 0">
                · <span class="activity__rate numeric tabular">{{ rate(transfers.activity.bytesPerSecond) }}</span></template
              >
            </span>
            <span class="seal" :class="`seal--${connection.tone}`" role="status" data-testid="status">
              <span class="seal__star" aria-hidden="true" />{{ connection.text }}
            </span>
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
        <div class="folio__corner" aria-hidden="true"><div class="ornament" /></div>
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

<style>
/*
 * The spine, here and in the drawer that holds it on smaller screens (which isn't inside this component): lapis in
 * both themes, so Nuxt UI's colours are set anew inside it.
 */
.spine {
  --ui-bg: var(--color-nav);
  --ui-bg-elevated: var(--color-nav-raised);
  --ui-text: var(--color-nav-text);
  --ui-text-highlighted: var(--color-nav-text);
  --ui-text-muted: var(--color-nav-muted);
  --ui-text-dimmed: var(--color-nav-muted);
  --ui-text-toned: var(--color-nav-muted);
  --ui-border: var(--color-nav-border);
  --ui-primary: var(--color-nav-accent);
  --color-text: var(--color-nav-text);
  --color-text-muted: var(--color-nav-muted);
  /* Nuxt UI positions it: relative beside the page, fixed in the drawer */
  isolation: isolate;
  background: var(--color-nav);
  color: var(--color-nav-text);
}
/* The ornament, strongest at the foot of the spine and fading upwards */
.spine__pattern {
  position: absolute;
  inset: 0;
  z-index: -1;
  -webkit-mask-image: linear-gradient(to top, black 0%, transparent 70%);
  mask-image: linear-gradient(to top, black 0%, transparent 70%);
}
.spine__pattern .ornament {
  --ornament-color: var(--color-nav-ornament);
  position: absolute;
  inset: 0;
}
.spine__brand {
  display: block;
  border-radius: var(--radius-md);
}
.spine__brand:focus-visible {
  outline: var(--line-medium) solid var(--color-nav-accent);
  outline-offset: var(--space-1);
}
.spine__group {
  padding-top: var(--space-2);
  color: var(--color-nav-muted);
  font-size: var(--text-2xs);
  font-weight: var(--weight-medium);
}
/* Each group's label hangs from a short copper rule, and its sections' rule from the middle of that */
.spine__group {
  position: relative;
}
.spine__group::before {
  content: '';
  width: var(--mark-lg);
  height: var(--line-thin);
  margin-right: var(--space-1);
  background: var(--color-nav-accent);
}
.spine__group::after {
  content: '';
  position: absolute;
  top: calc(var(--space-2) + 0.5lh + var(--space-1));
  bottom: 0;
  left: calc(var(--spacing) * 2.5 + var(--mark-lg) / 2);
  width: var(--line-thin);
  background: var(--color-nav-border);
}
.spine__link {
  font-weight: var(--weight-regular);
  letter-spacing: var(--tracking-nav);
}
.spine__link[aria-current='page'] {
  font-weight: var(--weight-medium);
}
/*
 * A group's sections hang from its label on a fine rule, down from the middle of the copper dash, and start where the
 * label's words do; an engine's pages hang the same way from the middle of the overview's icon, beside the group's rule.
 * The rules are drawn in the link's own indent, so its hover and the copper mark of the section shown sit beside its
 * words, the mark on its rule, and every count stays in one column.
 */
.spine__item {
  --spine-pad: calc(var(--spacing) * 2.5);
  --spine-dash: var(--mark-lg);
  --spine-icon: calc(var(--spacing) * 4.5);
  --spine-line: linear-gradient(var(--color-nav-border), var(--color-nav-border));
  /* From the dash's middle to the words: the indent a group's rule leaves before a section's icon */
  --spine-gap: calc(var(--space-1) + var(--spine-dash) / 2);
  --spine-group-rule: calc(var(--spine-pad) + var(--spine-dash) / 2);
  --spine-rule: var(--spine-group-rule);
  --spine-indent: calc(var(--spine-rule) + var(--spine-gap) - var(--spine-pad));
  padding-inline-start: calc(var(--spine-pad) + var(--spine-indent));
  background: var(--spine-line) no-repeat var(--spine-group-rule) 0 / var(--line-thin) 100%;
}
.spine__item::before {
  inset-inline-start: var(--spine-indent);
}
/* The section shown marks its stretch of the rule in copper */
.spine__item[aria-current='page']::after {
  content: '';
  position: absolute;
  inset-block: var(--space-1);
  inset-inline-start: calc(var(--spine-rule) - var(--line-medium) / 4);
  width: var(--line-medium);
  border-radius: var(--radius-full);
  background: var(--color-nav-accent);
}
/* The overview, with the engines' pages below it, starts their rule just below its icon */
.spine__parent {
  --spine-child-rule: calc(var(--spine-group-rule) + var(--spine-gap) + var(--spine-icon) / 2);
  background:
    var(--spine-line) no-repeat var(--spine-group-rule) 0 / var(--line-thin) 100%,
    var(--spine-line) no-repeat var(--spine-child-rule) 100% / var(--line-thin) calc(50% - var(--spine-icon) / 2 - var(--space-1));
}
.spine__engine {
  --spine-rule: calc(var(--spine-group-rule) + var(--spine-gap) + var(--spine-icon) / 2);
  background:
    var(--spine-line) no-repeat var(--spine-group-rule) 0 / var(--line-thin) 100%,
    var(--spine-line) no-repeat var(--spine-rule) 0 / var(--line-thin) 100%;
}
.spine__count {
  font-family: var(--font-numeric);
  font-stretch: var(--font-numeric-stretch);
  font-size: var(--text-2xs);
  font-variant-numeric: tabular-nums;
  color: var(--color-nav-muted);
}
.spine__footer {
  border-top: var(--line-thin) solid var(--color-nav-border);
}
</style>

<style scoped>
/* The folio: the page beside the spine, parchment with the ornament in its far corner */
:deep(.folio) {
  background: var(--color-surface-page);
}
:deep(.folio__body) {
  position: relative;
  isolation: isolate;
  padding-top: var(--space-8);
}
.folio__corner {
  position: absolute;
  top: 0;
  right: 0;
  z-index: -1;
  width: min(var(--corner-width), 70%);
  height: var(--corner-height);
  -webkit-mask-image: radial-gradient(circle at top right, black 0%, transparent 70%);
  mask-image: radial-gradient(circle at top right, black 0%, transparent 70%);
}
.folio__corner .ornament {
  position: absolute;
  inset: 0;
}
.content {
  counter-reset: chapter;
  width: 100%;
  max-width: var(--content-max-width);
  margin-inline: auto;
}
/* A page opens in one movement: each of its parts settles in after the one before */
.content > :deep(*) {
  animation: reveal-in var(--duration-reveal) var(--ease-reveal) both;
}
.content > :deep(:nth-child(2)) {
  animation-delay: calc(1 * var(--stagger));
}
.content > :deep(:nth-child(3)) {
  animation-delay: calc(2 * var(--stagger));
}
.content > :deep(:nth-child(4)) {
  animation-delay: calc(3 * var(--stagger));
}
.content > :deep(:nth-child(5)) {
  animation-delay: calc(4 * var(--stagger));
}
.content > :deep(:nth-child(n + 6)) {
  animation-delay: calc(5 * var(--stagger));
}
.content--offline :deep(.transfer-list) {
  opacity: 0.6;
}

/* The running head: no bar of its own, just a fine rule under what's running */
:deep(.running-head) {
  border-bottom: var(--line-thin) solid var(--color-border);
  background: color-mix(in srgb, var(--color-surface-page) 88%, transparent);
  backdrop-filter: blur(var(--blur-backdrop));
}
.running-head__brand {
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
/* The connection as a seal: an eight-pointed star in its state's colour, and its word */
.seal {
  display: inline-flex;
  align-items: center;
  gap: var(--space-1-5);
  margin-right: var(--space-1);
  padding: var(--space-0-5) var(--space-3) var(--space-0-5) var(--space-2);
  border: var(--line-thin) solid currentColor;
  border-radius: var(--radius-full);
  font-size: var(--text-xs);
  font-weight: var(--weight-medium);
}
.seal--live {
  color: var(--color-success);
}
.seal--connecting {
  color: var(--color-text-muted);
}
.seal--offline {
  color: var(--color-warning);
}
.seal__star {
  width: var(--mark-lg);
  height: var(--mark-lg);
  background: currentColor;
  clip-path: var(--marker-shape);
}
.seal--offline .seal__star {
  animation: turn var(--duration-turn) linear infinite;
}
@keyframes turn {
  to {
    transform: rotate(360deg);
  }
}
@media (max-width: 1023px) {
  .running-head__brand {
    display: block;
  }
}
@media (max-width: 639px) {
  .activity {
    display: none;
  }
  .seal {
    padding-right: var(--space-2);
    font-size: 0;
    gap: 0;
  }
}
</style>
