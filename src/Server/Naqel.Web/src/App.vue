<script setup lang="ts">
import { useRoute } from 'vue-router'
import AppShell from './components/layout/AppShell.vue'
import { usePageTitle } from './composables/usePageTitle'
import { useTheme } from './composables/useTheme'

const route = useRoute()
useTheme()
usePageTitle()
</script>

<template>
  <!-- Toasts at the bottom right, three at most; tooltips after 400 ms -->
  <UApp :toaster="{ position: 'bottom-right', max: 3 }" :tooltip="{ delayDuration: 400 }">
    <!-- Nothing until the first route is known, so the layout doesn't flash before signing in -->
    <template v-if="!route.name" />
    <RouterView v-else-if="route.meta.bare" />
    <AppShell v-else>
      <RouterView />
    </AppShell>
  </UApp>
</template>
