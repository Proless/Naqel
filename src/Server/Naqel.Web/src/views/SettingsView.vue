<script setup lang="ts">
import { useDesktop } from '../stores/desktop'
import PageHeader from '../components/layout/PageHeader.vue'
import DesktopOptions from '../components/settings/DesktopOptions.vue'
import TransferSettings from '../components/settings/TransferSettings.vue'
import AppearanceSettings from '../components/settings/AppearanceSettings.vue'
import SettingsSection from '../components/settings/SettingsSection.vue'

// Naqel's own settings, how the UI looks among them, and in the desktop app this computer's options. The plugins' sources are with the plugins,
// and the server's password and keys in Access.
const desktop = useDesktop()
</script>

<template>
  <div class="page">
    <PageHeader title="Settings" />
    <SettingsSection id="transfers" title="Transfers" description="How many run at once, how fast, and where downloads go when nothing says.">
      <TransferSettings />
    </SettingsSection>
    <SettingsSection id="appearance" title="Appearance" description="The design Naqel is drawn in, and whether it's light or dark, the same wherever it's shown.">
      <AppearanceSettings />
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
