<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import PageSheet from '../../components/common/PageSheet.vue'
import PageHeader from '../../components/layout/PageHeader.vue'
import AppearanceSettings from '../../components/settings/AppearanceSettings.vue'

// Light, dark, or as the system is
const { t } = useI18n()
</script>

<template>
  <div class="page">
    <PageHeader :title="t('settings.appearance.title')" />
    <PageSheet :label="t('settings.appearance.title')" padded><AppearanceSettings /></PageSheet>
  </div>
</template>
