<script setup lang="ts">
import ApiKeys from '../components/access/ApiKeys.vue'
import PasswordSettings from '../components/access/PasswordSettings.vue'
import PageHeader from '../components/layout/PageHeader.vue'
import SettingsSection from '../components/settings/SettingsSection.vue'

// Who may use the server: its password and API keys, which the desktop app's own API, for its window only, doesn't have
</script>

<template>
  <div class="page">
    <PageHeader title="Access" />
    <SettingsSection id="password" title="Password" description="Who may use the server: anyone who reaches it, or only who signs in.">
      <PasswordSettings />
    </SettingsSection>
    <SettingsSection id="keys" title="API keys" description="For apps and scripts, such as the desktop app connected to this server.">
      <ApiKeys />
    </SettingsSection>
  </div>
</template>

<style scoped>
.page {
  max-width: var(--content-max-width);
}
</style>
