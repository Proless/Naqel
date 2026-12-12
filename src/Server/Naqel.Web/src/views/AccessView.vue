<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import ApiKeys from '../components/access/ApiKeys.vue'
import PasswordSettings from '../components/access/PasswordSettings.vue'
import PageHeader from '../components/layout/PageHeader.vue'
import SettingsSection from '../components/settings/SettingsSection.vue'

const { t } = useI18n()

// Who may use the server: its password and API keys, which the desktop app's own API, for its window only, doesn't have
</script>

<template>
  <div class="page">
    <PageHeader :title="t('nav.access')" />
    <SettingsSection id="password" :title="t('access.password.title')" :description="t('access.password.description')">
      <PasswordSettings />
    </SettingsSection>
    <SettingsSection id="keys" :title="t('access.keys.title')" :description="t('access.keys.description')">
      <ApiKeys />
    </SettingsSection>
  </div>
</template>

<style scoped>
.page {
  max-width: var(--content-max-width);
}
</style>
