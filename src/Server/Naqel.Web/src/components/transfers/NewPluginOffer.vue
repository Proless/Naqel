<script setup lang="ts">
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'
import PluginCatalogDialog from '../plugins/PluginCatalogDialog.vue'

// The catalog, where something in New couldn't be added for want of a plugin: searched for the scheme of the links it's
// missing for, to download from or to upload to
defineProps<{ scheme: string; upload: boolean }>()
const { t } = useI18n()
const finding = ref(false)
</script>

<template>
  <div>
    <AppButton kind="secondary" icon="i-lucide-puzzle" @click="finding = true">{{ t('transfers.adding.findPlugin', { scheme }) }}</AppButton>
    <PluginCatalogDialog v-model:open="finding" :title="t('plugins.find')" :query="scheme" :description="upload ? t('transfers.adding.unhandledUpload', { scheme }) : t('transfers.adding.unhandledLinks', { scheme })" />
  </div>
</template>
