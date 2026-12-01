<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import { NConfigProvider, NDialogProvider, NGlobalStyle, NMessageProvider, darkTheme, useOsTheme } from 'naive-ui'
import AppLayout from './components/AppLayout.vue'

// Light or dark, as the system is
const osTheme = useOsTheme()
const theme = computed(() => (osTheme.value === 'dark' ? darkTheme : null))
const route = useRoute()
</script>

<template>
  <NConfigProvider :theme="theme">
    <NGlobalStyle />
    <NMessageProvider>
      <NDialogProvider>
        <!-- Nothing until the first route is known, so the layout doesn't flash before signing in -->
        <template v-if="!route.name" />
        <RouterView v-else-if="route.meta.bare" />
        <AppLayout v-else>
          <RouterView />
        </AppLayout>
      </NDialogProvider>
    </NMessageProvider>
  </NConfigProvider>
</template>
