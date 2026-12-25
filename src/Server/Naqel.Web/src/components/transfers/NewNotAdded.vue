<script setup lang="ts">
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'
import type { NotAdded } from '../../lib/new-transfers'
import PluginCatalogDialog from '../plugins/PluginCatalogDialog.vue'

// What of New couldn't be added, each with why; and where nothing handles it, the catalog to find a plugin in, searched for
// what's missing (search, and reason to say why there)
defineProps<{ failed: NotAdded[]; search: string | null; reason: string }>()
const { t } = useI18n()
const finding = ref(false)
</script>

<template>
  <ul v-if="failed.length" class="problems" role="alert">
    <li v-for="{ what, error } in failed" :key="what"><span class="numeric">{{ what }}</span>: {{ error }}</li>
  </ul>
  <template v-if="search">
    <AppButton kind="secondary" icon="i-lucide-puzzle" class="self-start" @click="finding = true">{{ t('transfers.adding.findPlugin', { scheme: search }) }}</AppButton>
    <PluginCatalogDialog v-model:open="finding" :title="t('plugins.find')" :query="search" :description="reason" />
  </template>
</template>

<style scoped>
.problems {
  margin: 0;
  padding-inline-start: var(--space-4);
  color: var(--color-danger);
  font-size: var(--text-xs);
  overflow-wrap: anywhere;
}
</style>
