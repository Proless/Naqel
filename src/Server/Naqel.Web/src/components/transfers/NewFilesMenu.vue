<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useDesktop } from '../../stores/desktop'
import { useNewTransfer } from '../../stores/new-transfer'
import ChooseFilesDialog from './ChooseFilesDialog.vue'

// Files for New: from a location, from the computer in the desktop app, or torrent files of this device, which the server keeps
const draft = useNewTransfer()
const desktop = useDesktop()
const { t } = useI18n()

const choosing = ref(false)
const torrents = ref<HTMLInputElement | null>(null)
const items = computed<DropdownMenuItem[]>(() => [
  { label: t('transfers.adding.fromLocation'), icon: 'i-lucide-folder', onSelect: () => (choosing.value = true) },
  ...(desktop.available ? [{ label: t('transfers.adding.fromComputer'), icon: 'i-lucide-monitor', onSelect: () => void pickFiles() }] : []),
  { label: t('transfers.adding.torrentFile'), icon: 'i-lucide-file-up', onSelect: () => torrents.value?.click() },
])

async function pickFiles(): Promise<void> {
  const files = await desktop.pickFiles(t('transfers.adding.chooseFiles')).catch(() => [])
  draft.addFiles(files.map(({ name, uri }) => ({ name, uri, isFolder: false, size: null })))
}
async function torrentsPicked(event: Event): Promise<void> {
  const picker = event.target as HTMLInputElement
  await draft.storeFiles([...(picker.files ?? [])])
  // The same file can be picked again
  picker.value = ''
}
</script>

<template>
  <div class="new-files">
    <UDropdownMenu :items="items" :content="{ align: 'end' }">
      <AppButton kind="secondary" icon="i-lucide-files" :aria-label="t('transfers.adding.chooseFiles')" :loading="draft.storing">
        <span class="new-files__label">{{ t('transfers.adding.chooseFiles') }}</span>
      </AppButton>
    </UDropdownMenu>
    <input ref="torrents" type="file" accept=".torrent" multiple class="hidden" tabindex="-1" aria-hidden="true" data-testid="torrent-files" @change="torrentsPicked" />
    <ChooseFilesDialog v-model:open="choosing" @choose="draft.addFiles" />
  </div>
</template>

<style scoped>
@container new-bar (max-width: 799px) {
  .new-files__label {
    display: none;
  }
}
</style>
