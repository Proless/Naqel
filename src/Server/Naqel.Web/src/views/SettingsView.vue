<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useDesktop } from '../stores/desktop'
import PageHeader from '../components/layout/PageHeader.vue'
import DesktopOptions from '../components/settings/DesktopOptions.vue'
import TransferSettings from '../components/settings/TransferSettings.vue'
import AppearanceSettings from '../components/settings/AppearanceSettings.vue'
import LanguageSettings from '../components/settings/LanguageSettings.vue'
import SettingsSection from '../components/settings/SettingsSection.vue'

const { t } = useI18n()

// Naqel's own settings, how the UI looks among them, and in the desktop app this computer's options. The plugins' sources are with the plugins,
// and the server's password and keys in Access.
const desktop = useDesktop()
</script>

<template>
  <div class="page">
    <PageHeader :title="t('nav.settings')" />
    <SettingsSection id="transfers" :title="t('settings.transfers.title')" :description="t('settings.transfers.description')">
      <TransferSettings />
    </SettingsSection>
    <SettingsSection id="appearance" :title="t('settings.appearance.title')" :description="t('settings.appearance.description')">
      <AppearanceSettings />
    </SettingsSection>
    <SettingsSection id="language" :title="t('settings.language.title')" :description="t('settings.language.description')">
      <LanguageSettings />
    </SettingsSection>
    <SettingsSection v-if="desktop.available" id="computer" :title="t('settings.computer.title')" :description="t('settings.computer.description')">
      <DesktopOptions />
    </SettingsSection>
  </div>
</template>

<style scoped>
.page {
  max-width: var(--content-max-width);
}
</style>
