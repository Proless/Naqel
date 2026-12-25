<script setup lang="ts">
import { computed, watchEffect } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'
import PageHeader from '../../components/layout/PageHeader.vue'
import PluginSettings from '../../components/plugins/PluginSettings.vue'
import { translatePlugin } from '../../i18n/plugins'
import { joinParts } from '../../i18n'
import { usePlugins } from '../../stores/plugins'

// A loaded plugin's settings and lists, at an address of its own; one without any leads to the plugins, once they're
// listed
const plugins = usePlugins()
const route = useRoute()
const router = useRouter()
const { t } = useI18n()
const plugin = computed(() => plugins.withSettings.find((each) => each.id === route.params.pluginId))
const about = computed(() => {
  const { id, description, version, authors } = plugin.value!
  return joinParts(description && translatePlugin(id, 'description', description), version, authors && t('plugins.by', { authors }))
})
watchEffect(() => {
  if (route.name === 'plugin-settings' && !plugin.value && plugins.loaded) void router.replace('/settings/plugins')
})
</script>

<template>
  <div class="page">
    <template v-if="plugin">
      <PageHeader :title="plugin.name" :subtitle="about" />
      <PluginSettings :key="plugin.id" :plugin="plugin" />
    </template>
  </div>
</template>
