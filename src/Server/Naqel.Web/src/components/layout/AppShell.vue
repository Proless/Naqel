<script setup lang="ts">
import { watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import NoPasswordBanner from '../access/NoPasswordBanner.vue'
import QuestionDialog from '../questions/QuestionDialog.vue'
import AppHeader from './AppHeader.vue'
import AppNav from './AppNav.vue'
import { useDesktop } from '../../stores/desktop'
import { useServer } from '../../stores/server'

// The frame around every section: the side bar, the bar above the page, and the section itself, which settles in as it
// opens, over the design's ornament in the page's corner. A design decorates it as part-page and part-page-ornament.
const server = useServer()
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
</script>

<template>
  <UDashboardGroup unit="px" :persistent="false">
    <AppNav />
    <UDashboardPanel id="main" :ui="{ root: 'part-page', body: 'part-page__body' }">
      <template #header>
        <AppHeader />
      </template>
      <template #body>
        <div class="part-page-ornament" aria-hidden="true"><div class="ornament" /></div>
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
:deep(.part-page) {
  background: var(--color-surface-page);
}
:deep(.part-page__body) {
  position: relative;
  isolation: isolate;
  padding-top: var(--space-8);
}
.part-page-ornament {
  position: absolute;
  top: 0;
  inset-inline-end: 0;
  z-index: -1;
  width: min(var(--corner-width), 70%);
  height: var(--corner-height);
}
.part-page-ornament .ornament {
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
</style>
