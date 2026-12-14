<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useDesktop } from '../stores/desktop'
import PageHeader from '../components/layout/PageHeader.vue'
import DesktopOptions from '../components/settings/DesktopOptions.vue'
import TransferSettings from '../components/settings/TransferSettings.vue'
import AppearanceSettings from '../components/settings/AppearanceSettings.vue'
import LanguageSettings from '../components/settings/LanguageSettings.vue'
import PageSection from '../components/common/PageSection.vue'

const { t } = useI18n()

// Naqel's own settings, how the UI looks among them, and in the desktop app this computer's options. The plugins' sources are with the plugins,
// and the server's password and keys in Access.
const desktop = useDesktop()
</script>

<template>
  <div class="page">
    <PageHeader :title="t('nav.settings')" />
    <PageSection id="transfers" :title="t('settings.transfers.title')" :description="t('settings.transfers.description')">
      <TransferSettings />
    </PageSection>
    <PageSection id="appearance" :title="t('settings.appearance.title')" :description="t('settings.appearance.description')">
      <AppearanceSettings />
    </PageSection>
    <PageSection id="language" :title="t('settings.language.title')" :description="t('settings.language.description')">
      <LanguageSettings />
    </PageSection>
    <PageSection v-if="desktop.available" id="computer" :title="t('settings.computer.title')" :description="t('settings.computer.description')">
      <DesktopOptions />
    </PageSection>
  </div>
</template>

<style scoped>
.page {
  max-width: var(--content-max-width);
}
</style>
