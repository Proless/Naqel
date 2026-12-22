<script setup lang="ts">
import { actionLink, actionLooks, actionTitle, type ViewAction } from '../../lib/views'

// A view's buttons, a page's or a question's, in the plugin's words (under `prefix`), each looking as its kind says: one
// pressed is busy until the plugin answers, and the others wait for it. One with a web page opens it in a new tab
// instead, and is never pressed; one with another kind of address isn't shown.
// Parts: part-view-actions
const props = defineProps<{ actions: readonly ViewAction[]; pluginId: string | null; prefix: string; pressing?: { action: string; row: string | null } | null }>()
const emit = defineEmits<{ press: [action: ViewAction] }>()
const shown = (action: ViewAction) => !action.url || actionLink(action) !== null
</script>

<template>
  <div class="view-actions part-view-actions">
    <template v-for="action in props.actions" :key="action.key">
      <AppButton
        v-if="actionLink(action)"
        :kind="actionLooks[action.kind]"
        :to="actionLink(action)!"
        target="_blank"
        rel="noopener noreferrer"
        trailing-icon="i-lucide-external-link"
        :data-action="action.key"
      >
        {{ actionTitle(pluginId, prefix, action) }}
      </AppButton>
      <AppButton
        v-else-if="shown(action)"
        type="button"
        :kind="actionLooks[action.kind]"
        :loading="pressing?.action === action.key && pressing.row === null"
        :disabled="pressing != null"
        :data-action="action.key"
        @click="emit('press', action)"
      >
        {{ actionTitle(pluginId, prefix, action) }}
      </AppButton>
    </template>
  </div>
</template>

<style scoped>
.view-actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
}
</style>
