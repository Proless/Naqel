<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import ConfirmDialog from '../common/ConfirmDialog.vue'
import type { PluginPackage } from '../../lib/plugins'
import { usePlugins } from '../../stores/plugins'

// Asks before the first plugin from someone is installed, or one takes the place of another's with the same id, saying who that is, as far as anyone checked: the owners on
// nuget.org, or only the source, where nobody does. Closing it any other way than by its button is a no.
const props = defineProps<{ asking: PluginPackage | null }>()
const emit = defineEmits<{ answer: [install: boolean] }>()
const plugins = usePlugins()
const { t } = useI18n()

// Still named while the dialog leaves
const shown = ref(props.asking)
watch(
  () => props.asking,
  (now) => {
    if (now) shown.value = now
  },
)

const open = computed({
  get: () => props.asking !== null,
  set: (now) => {
    if (!now) emit('answer', false)
  },
})
const description = computed(() => {
  const found = shown.value
  if (!found) return ''
  if (found.replacesAnother) return t('plugins.publisher.replaces', { id: found.id, from: found.owners.join(', ') || plugins.sourceName(found.source) })
  return found.owners.length > 0 ? t('plugins.publisher.owned', { owners: found.owners.join(', ') }) : t('plugins.publisher.unknown', { source: plugins.sourceName(found.source) })
})
</script>

<template>
  <ConfirmDialog
    v-model:open="open"
    :title="t('plugins.publisher.title', { title: shown?.title })"
    :description="description"
    :action="t('plugins.actions.install')"
    :run="async () => emit('answer', true)"
  >
    <p>{{ t('plugins.publisher.access') }}</p>
  </ConfirmDialog>
</template>
