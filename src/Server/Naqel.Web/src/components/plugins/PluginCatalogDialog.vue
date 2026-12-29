<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import PluginCatalog from './PluginCatalog.vue'

// The catalog in a dialog: to add a plugin from the plugins' page, or where one is missing, such as for a link nothing
// handles, searched for what's missing as it opens, to install it and go on where the user was
const open = defineModel<boolean>('open', { default: false })
const { t } = useI18n()
defineProps<{ title: string; description?: string; query?: string; own?: boolean }>()
</script>

<template>
  <AppDialog size="xl" v-model:open="open" :title="title" :description="description" data-testid="plugin-catalog">
    <template #body>
      <PluginCatalog v-if="open" :query="query" :own="own" />
    </template>
    <template #footer>
      <div class="actions">
        <AppButton @click="open = false">{{ t('plugins.catalogDone') }}</AppButton>
      </div>
    </template>
  </AppDialog>
</template>

<style scoped>
.actions {
  display: flex;
  justify-content: flex-end;
  width: 100%;
}
</style>
