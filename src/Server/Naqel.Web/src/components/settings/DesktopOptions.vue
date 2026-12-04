<script setup lang="ts">
import { onMounted, ref } from 'vue'
import type { DesktopOption } from '../../api/host'
import { useDesktop } from '../../stores/desktop'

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
  <template v-else-if="desktop.options">
    <USwitch
      :model-value="desktop.options.startsWithSystem"
      :disabled="!desktop.options.canStartWithSystem || busy !== null"
      :loading="busy === 'startsWithSystem'"
      label="Start with the system"
      :description="desktop.options.canStartWithSystem ? 'Naqel starts in the tray when you sign in.' : 'This system can\'t start Naqel when you sign in.'"
      @update:model-value="(value) => set('startsWithSystem', value)"
    />
    <USwitch
      :model-value="desktop.options.opensTorrents"
      :disabled="!desktop.options.canOpenTorrents || busy !== null"
      :loading="busy === 'opensTorrents'"
      label="Open magnet links and torrent files with Naqel"
      :description="desktop.options.canOpenTorrents ? 'They come to New download.' : 'This system can\'t open them with Naqel.'"
      @update:model-value="(value) => set('opensTorrents', value)"
    />
  </template>
  <p v-if="problem" class="problem" role="alert">{{ problem }}</p>
</template>

<style scoped>
.problem {
  color: var(--color-danger);
}
</style>
