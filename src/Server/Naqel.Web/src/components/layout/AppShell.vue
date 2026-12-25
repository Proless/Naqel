<script setup lang="ts">
import { onMounted, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'
import NoPasswordBanner from '../access/NoPasswordBanner.vue'
import PromptDialog from '../prompts/PromptDialog.vue'
import BottomBar from './BottomBar.vue'
import SideBar from './SideBar.vue'
import { useWide } from '../../composables/useWide'
import { useDesktop } from '../../stores/desktop'
import { useLocations } from '../../stores/locations'
import { usePlugins } from '../../stores/plugins'
import { useServer } from '../../stores/server'

// The frame around every page: the side bar beside it, or below 1024px a bar at the bottom, and the page itself, whose
// parts settle in as it opens; where there's room, a page can have something beside it
const server = useServer()
const desktop = useDesktop()
const locations = useLocations()
const plugins = usePlugins()
const route = useRoute()
const router = useRouter()
const wide = useWide()
const { t } = useI18n()

// The side bar has the locations and the plugins' pages
onMounted(() => {
  if (!locations.loaded) void locations.load().catch(() => undefined)
  if (!plugins.loaded) void plugins.load().catch(() => undefined)
})

// Links another start of Naqel hands over open in New, on the transfers
watch(
  () => desktop.handedOver,
  (links) => {
    if (links && route.name !== 'transfers') void router.push('/transfers')
  },
)
</script>

<template>
  <div class="shell">
    <SideBar v-if="wide" />
    <main class="shell__page" :class="{ 'shell__page--offline': server.status === 'offline' }">
      <!-- The side bar says it where there is one -->
      <p v-if="!wide && server.status === 'offline'" class="shell__offline" role="status">{{ t('header.reconnecting') }}</p>
      <NoPasswordBanner v-if="server.access && !server.access.passwordSet && !server.access.desktop" />
      <slot />
    </main>
    <!-- What's shown beside the page, such as a transfer's details: the page puts it here -->
    <div id="beside" />
    <BottomBar v-if="!wide" />
    <!-- A plugin's prompt, such as while signing in to an account, opens on whichever page is shown -->
    <PromptDialog />
  </div>
</template>

<style scoped>
.shell {
  display: grid;
  grid-template-columns: var(--sidebar-width) minmax(0, 1fr) auto;
  min-height: 100dvh;
}
.shell__page {
  --page-padding: var(--space-6);

  width: 100%;
  max-width: calc(var(--content-max-width) + 2 * var(--page-padding));
  margin-inline: auto;
  padding: var(--space-5) var(--page-padding) var(--space-8);
}
.shell__offline {
  margin: calc(-1 * var(--space-5)) calc(-1 * var(--page-padding)) var(--space-5);
  padding: var(--space-1) var(--page-padding);
  background: var(--color-warning-soft);
  color: var(--color-warning);
  font-size: var(--text-sm);
  font-weight: var(--weight-medium);
  text-align: center;
}
/* What it shows may be out of date */
.shell__page--offline :deep(.groups) {
  opacity: 0.6;
}
@media (max-width: 1023px) {
  .shell {
    grid-template-columns: minmax(0, 1fr);
  }
  .shell__page {
    /* Above the bar at the bottom */
    padding-bottom: calc(var(--bar-height) + var(--space-8) + env(safe-area-inset-bottom));
  }
}
@media (max-width: 639px) {
  .shell__page {
    --page-padding: var(--space-3);
  }
}
</style>
