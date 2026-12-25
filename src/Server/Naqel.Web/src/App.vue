<script setup lang="ts">
import { useRoute } from 'vue-router'
import AppShell from './components/layout/AppShell.vue'
import { usePageTitle } from './composables/usePageTitle'
import { applyAppearance } from './composables/useAppearance'
import { applyLanguage } from './composables/useLanguage'
import { useEndedNotices } from './composables/useEndedNotices'
import { dialogOpen } from './composables/useOpenDialogs'

const route = useRoute()
applyAppearance()
const { ui, dir } = applyLanguage()
usePageTitle()
useEndedNotices()
</script>

<template>
  <!-- Toasts at the bottom of the line's end, right or left, three at most, and at the top while a dialog is open, as its
       buttons are at the bottom; tooltips after 400 ms -->
  <UApp :toaster="{ position: dialogOpen ? 'top-center' : dir === 'rtl' ? 'bottom-left' : 'bottom-right', max: 3 }" :tooltip="{ delayDuration: 400 }" :locale="ui">
    <!-- Nothing until the first route is known, so the layout doesn't flash before signing in -->
    <template v-if="route.matched.length === 0" />
    <RouterView v-else-if="route.meta.bare" />
    <AppShell v-else>
      <RouterView />
    </AppShell>
  </UApp>
</template>
