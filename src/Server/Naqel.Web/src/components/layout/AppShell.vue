<script setup lang="ts">
import { DialogContent, DialogOverlay, DialogPortal, DialogRoot, DialogTitle, VisuallyHidden } from 'reka-ui'
import AppHeader from './AppHeader.vue'
import AppSidebar from './AppSidebar.vue'
import { useLayout } from '../../composables/useLayout'
import { useServer } from '../../stores/server'
import NoPasswordBanner from '../access/NoPasswordBanner.vue'

// The page around every section: the header, the side bar (a drawer on phones), and the section itself
const { small, drawerOpen } = useLayout()
const server = useServer()
</script>

<template>
  <div class="shell">
    <a class="skip" href="#main">Skip to content</a>
    <AppHeader />
    <div class="shell__body">
      <aside v-if="!small" class="shell__sidebar"><AppSidebar /></aside>
      <DialogRoot v-else v-model:open="drawerOpen">
        <DialogPortal>
          <DialogOverlay class="dialog-overlay" />
          <DialogContent class="drawer">
            <VisuallyHidden><DialogTitle>Sections</DialogTitle></VisuallyHidden>
            <AppSidebar in-drawer @navigate="drawerOpen = false" />
          </DialogContent>
        </DialogPortal>
      </DialogRoot>
      <main id="main" class="shell__main" :class="{ 'shell__main--offline': server.status === 'offline' }" tabindex="-1">
        <NoPasswordBanner v-if="server.access && !server.access.passwordSet" />
        <slot />
      </main>
    </div>
  </div>
</template>

<style scoped>
.shell {
  display: flex;
  flex-direction: column;
  min-height: 100vh;
}
.skip {
  position: absolute;
  left: var(--space-2);
  top: -100px;
  z-index: var(--z-toast);
  padding: var(--space-2) var(--space-3);
  border-radius: var(--radius-md);
  background: var(--color-bg);
}
.skip:focus {
  top: var(--space-2);
}
.shell__body {
  display: flex;
  flex: 1;
  min-height: 0;
}
.shell__sidebar {
  position: sticky;
  top: var(--header-height);
  height: calc(100vh - var(--header-height));
  flex: none;
  border-right: 1px solid var(--color-border);
  background: var(--color-bg-subtle);
}
.shell__main {
  flex: 1;
  min-width: 0;
  padding: var(--space-6);
  outline: none;
  transition: opacity var(--duration-base) var(--ease-out);
}
.shell__main--offline :deep(.download-list) {
  opacity: 0.6;
}
@media (max-width: 639px) {
  .shell__main {
    padding: var(--space-4);
  }
}
</style>

<style>
.drawer {
  position: fixed;
  top: 0;
  bottom: 0;
  left: 0;
  z-index: var(--z-dialog);
  background: var(--color-bg);
  box-shadow: var(--shadow-lg);
  animation: drawer-in var(--duration-slow) var(--ease-out);
}
@keyframes drawer-in {
  from {
    transform: translateX(-100%);
  }
}
</style>
