<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { entriesOfFiles, pickFiles } from '../../lib/device-files'
import { useDesktop } from '../../stores/desktop'
import { useNewTransfer } from '../../stores/new-transfer'
import ChooseFilesDialog from './ChooseFilesDialog.vue'

// Files for New: from a location, from the computer in the desktop app, which reads them itself, or from this device, which this
// page sends
const draft = useNewTransfer()
const desktop = useDesktop()
const { t } = useI18n()

const choosing = ref(false)
const items = computed<DropdownMenuItem[]>(() => [
  { label: t('transfers.adding.fromLocation'), icon: 'i-lucide-folder', onSelect: () => (choosing.value = true) },
  ...(desktop.available
    ? [
        { label: t('transfers.adding.filesOfComputer'), icon: 'i-lucide-monitor', onSelect: () => void pickOfComputer() },
        { label: t('transfers.adding.folderOfComputer'), icon: 'i-lucide-folder-search', onSelect: () => void pickFolderOfComputer() },
      ]
    : [
        { label: t('transfers.adding.filesOfDevice'), icon: 'i-lucide-file-up', onSelect: () => void pickOfDevice(false) },
        { label: t('transfers.adding.folderOfDevice'), icon: 'i-lucide-folder-up', onSelect: () => void pickOfDevice(true) },
      ]),
])

async function pickOfComputer(): Promise<void> {
  const files = await desktop.pickFiles(t('transfers.adding.chooseFiles')).catch(() => [])
  void draft.addFiles(files.map(({ name, uri }) => ({ name, uri, isFolder: false, size: null })))
}
async function pickFolderOfComputer(): Promise<void> {
  const folder = await desktop.pickFolder(t('transfers.adding.chooseFolder')).catch(() => null)
  if (folder) draft.start(folder.uri)
}
async function pickOfDevice(folder: boolean): Promise<void> {
  const files = await pickFiles(folder)
  if (files.length > 0) await draft.addFromDevice(Promise.resolve(entriesOfFiles(files)))
}
</script>

<template>
  <div class="new-files">
    <UDropdownMenu :items="items" :content="{ align: 'end' }">
      <AppButton kind="secondary" icon="i-lucide-files" :aria-label="t('transfers.adding.chooseFiles')" :loading="draft.storing">
        <span class="new-files__label">{{ t('transfers.adding.chooseFiles') }}</span>
      </AppButton>
    </UDropdownMenu>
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
