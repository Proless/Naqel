<script setup lang="ts">
import { useDesktop } from '../stores/desktop'
import PageHeader from '../components/layout/PageHeader.vue'
import DesktopOptions from '../components/settings/DesktopOptions.vue'
import DownloadSettings from '../components/settings/DownloadSettings.vue'
import SettingsSection from '../components/settings/SettingsSection.vue'

// Naqel's own settings, and in the desktop app this computer's options. The plugins' sources are with the plugins,
// and the server's password and keys in Access.
const desktop = useDesktop()
</script>

<template>
  <div class="page">
    <PageHeader title="Settings" />
    <SettingsSection id="downloads" title="Transfers" description="How many run at once, how fast, and where downloads go when nothing says.">
      <DownloadSettings />
    </SettingsSection>
    <SettingsSection v-if="desktop.available" id="computer" title="This computer" description="The desktop app's own options, which belong to this computer.">
      <DesktopOptions />
    </SettingsSection>
  </div>
</template>

<style scoped>
.page {
  max-width: var(--content-max-width);
}
</style>
