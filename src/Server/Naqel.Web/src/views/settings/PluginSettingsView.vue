<script setup lang="ts">
import { computed, watchEffect } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import PageHeader from '../../components/layout/PageHeader.vue'
import PluginSettings from '../../components/plugins/PluginSettings.vue'
import { translatePlugin } from '../../i18n/plugins'
import { versionOf } from '../../lib/plugins'
import { usePlugins } from '../../stores/plugins'

// A loaded plugin's settings and lists, at an address of its own; one without any leads to the plugins, once they're
// listed
const plugins = usePlugins()
const route = useRoute()
const router = useRouter()
const plugin = computed(() => plugins.withSettings.find((each) => each === plugins.atAddress(route.params.plugin)))
const about = computed(() => plugin.value?.description && translatePlugin(plugin.value.id, 'description', plugin.value.description))
watchEffect(() => {
  if (route.name === 'plugin-settings' && !plugin.value && plugins.loaded) void router.replace('/settings/plugins')
})
</script>

<template>
  <div class="page">
    <template v-if="plugin">
      <PageHeader :title="plugin.name" :note="versionOf(plugin)" :subtitle="about || undefined" />
      <PluginSettings :key="plugin.id" :plugin="plugin" />
    </template>
  </div>
</template>
