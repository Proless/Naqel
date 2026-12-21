<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { onMounted, ref } from 'vue'
import type { DesktopOption } from '../../api/host'
import FieldGroup from '../common/FieldGroup.vue'
import { useDesktop } from '../../stores/desktop'

const { t } = useI18n()

// The desktop app's own options, which belong to this computer: starting with the system, in the tray, and opening
// magnet links and torrent files. Each takes effect as it's switched; what the system refuses says why, and the
// switch shows what the system has
const desktop = useDesktop()
const problem = ref<string | null>(null)
const busy = ref<DesktopOption | null>(null)

onMounted(() => void desktop.loadOptions().catch((error: unknown) => (problem.value = error instanceof Error ? error.message : String(error))))

async function set(option: DesktopOption, value: boolean): Promise<void> {
  busy.value = option
  problem.value = null
  try {
    await desktop.setOption(option, value)
  } catch (error) {
    problem.value = error instanceof Error ? error.message : String(error)
    await desktop.loadOptions().catch(() => undefined)
  } finally {
    busy.value = null
  }
}
</script>

<template>
  <USkeleton v-if="!desktop.options && !problem" class="h-16 w-full" />
  <FieldGroup v-else-if="desktop.options" layout="rows">
    <USwitch
      class="field"
      :model-value="desktop.options.startsWithSystem"
      :disabled="!desktop.options.canStartWithSystem || busy !== null"
      :loading="busy === 'startsWithSystem'"
      :label="t('settings.desktop.startWithSystem')"
      :description="desktop.options.canStartWithSystem ? t('settings.desktop.startsInTray') : t('settings.desktop.cantStart')"
      @update:model-value="(value) => set('startsWithSystem', value)"
    />
    <USwitch
      class="field"
      :model-value="desktop.options.opensTorrents"
      :disabled="!desktop.options.canOpenTorrents || busy !== null"
      :loading="busy === 'opensTorrents'"
      :label="t('settings.desktop.openTorrents')"
      :description="desktop.options.canOpenTorrents ? undefined : t('settings.desktop.cantOpen')"
      @update:model-value="(value) => set('opensTorrents', value)"
    />
  </FieldGroup>
  <p v-if="problem" class="problem" role="alert">{{ problem }}</p>
</template>

<style scoped>
.problem {
  color: var(--color-danger);
}
</style>
