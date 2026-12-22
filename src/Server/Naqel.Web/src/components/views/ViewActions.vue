<script setup lang="ts">
import { actionLooks, actionTitle } from '../../lib/pages'
import type { ViewAction } from '../../lib/views'

// A page's buttons, in the plugin's words, each looking as its kind says: one pressed is busy until the plugin answers,
// and the others wait for it.
// Parts: part-view-actions
defineProps<{ actions: readonly ViewAction[]; pluginId: string | null; page: string; pressing?: { action: string; row: string | null } | null }>()
const emit = defineEmits<{ press: [action: ViewAction] }>()
</script>

<template>
  <div class="view-actions part-view-actions">
    <AppButton
      v-for="action in actions"
      :key="action.key"
      type="button"
      :kind="actionLooks[action.kind]"
      :loading="pressing?.action === action.key && pressing.row === null"
      :disabled="pressing != null"
      :data-action="action.key"
      @click="emit('press', action)"
    >
      {{ actionTitle(pluginId, page, action) }}
    </AppButton>
  </div>
</template>

<style scoped>
.view-actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
}
</style>
