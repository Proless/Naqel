<script setup lang="ts">
import { TooltipProvider } from 'reka-ui'
import { useRoute } from 'vue-router'
import AppShell from './components/layout/AppShell.vue'
import ToastRegion from './components/ui/ToastRegion.vue'
import { usePageTitle } from './composables/usePageTitle'
import { useTheme } from './composables/useTheme'

const route = useRoute()
useTheme()
usePageTitle()
</script>

<template>
  <TooltipProvider :delay-duration="400">
    <!-- Nothing until the first route is known, so the layout doesn't flash before signing in -->
    <template v-if="!route.name" />
    <RouterView v-else-if="route.meta.bare" />
    <AppShell v-else>
      <RouterView />
    </AppShell>
    <ToastRegion />
  </TooltipProvider>
</template>
