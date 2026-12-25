<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import PageSheet from '../../components/common/PageSheet.vue'
import PageHeader from '../../components/layout/PageHeader.vue'
import PluginSources from '../../components/plugins/PluginSources.vue'

// Where the catalog finds plugins
const { t } = useI18n()
</script>

<template>
  <div class="page">
    <PageHeader :title="t('settings.pluginSources.title')" :subtitle="t('settings.pluginSources.description')" />
    <PageSheet id="pluginSources" :label="t('settings.pluginSources.title')" padded><PluginSources /></PageSheet>
  </div>
</template>
