<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import PageSheet from '../../components/common/PageSheet.vue'
import PageHeader from '../../components/layout/PageHeader.vue'
import LanguageSettings from '../../components/settings/LanguageSettings.vue'

// The language the UI speaks
const { t } = useI18n()
</script>

<template>
  <div class="page">
    <PageHeader :title="t('settings.language.title')" />
    <PageSheet :label="t('settings.language.title')" padded><LanguageSettings /></PageSheet>
  </div>
</template>
