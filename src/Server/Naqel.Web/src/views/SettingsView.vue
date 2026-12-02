<script setup lang="ts">
import ApiKeys from '../components/access/ApiKeys.vue'
import PasswordSettings from '../components/access/PasswordSettings.vue'
import PageHeader from '../components/layout/PageHeader.vue'
import DownloadSettings from '../components/settings/DownloadSettings.vue'
import PluginSources from '../components/settings/PluginSources.vue'
import SettingsSection from '../components/settings/SettingsSection.vue'

// Naqel's own settings, as the desktop's Settings, and the server's access: its password and API keys
</script>

<template>
  <div class="page">
    <PageHeader title="Settings" />
    <SettingsSection id="downloads" title="Downloads" description="How many run at once, how fast, and where they go when nothing says.">
      <DownloadSettings />
    </SettingsSection>
    <SettingsSection id="sources" title="Plugin sources" description="Where the catalog in Plugins finds plugins to install.">
      <PluginSources />
    </SettingsSection>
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
