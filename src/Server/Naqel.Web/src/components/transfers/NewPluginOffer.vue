<script setup lang="ts">
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'
import PluginCatalogDialog from '../plugins/PluginCatalogDialog.vue'

// The catalog, where something in New needs a plugin, searched for what it needs: a kind of link nothing handles, or a page
// whose videos a plugin could find
defineProps<{ query: string; label: string; description: string; link?: boolean }>()
const { t } = useI18n()
const finding = ref(false)
</script>

<template>
  <div>
    <AppButton :kind="link ? 'accent-link' : 'secondary'" icon="i-lucide-puzzle" :class="{ 'p-0': link }" @click="finding = true">{{ label }}</AppButton>
    <PluginCatalogDialog v-model:open="finding" :title="t('plugins.find')" :query="query" :description="description" />
  </div>
</template>
