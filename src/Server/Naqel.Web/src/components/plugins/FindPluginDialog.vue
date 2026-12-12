<script setup lang="ts">
import PluginCatalog from './PluginCatalog.vue'

// The catalog where a plugin is missing, such as for a link nothing handles: searched for what it's missing as it
// opens, to install one and go on where the user was, without going to Settings first
const open = defineModel<boolean>('open', { default: false })
defineProps<{ query: string; reason: string }>()
</script>

<template>
  <AppDialog size="xl" v-model:open="open" title="Find a plugin" :description="reason" >
    <template #body>
      <PluginCatalog v-if="open" :query="query" />
    </template>
    <template #footer>
      <div class="actions">
        <AppButton @click="open = false">Done</AppButton>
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
