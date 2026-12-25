<script setup lang="ts">
import { watchEffect } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRouter } from 'vue-router'
import PageSheet from '../../components/common/PageSheet.vue'
import PageHeader from '../../components/layout/PageHeader.vue'
import DesktopOptions from '../../components/settings/DesktopOptions.vue'
import { useDesktop } from '../../stores/desktop'
import { useServer } from '../../stores/server'

// The desktop app's own options, only in its window: the page waits while the app may still answer, and elsewhere
// leads to the settings
const desktop = useDesktop()
const server = useServer()
const router = useRouter()
const { t } = useI18n()
watchEffect(() => {
  if (!desktop.available && (desktop.known || !server.access?.desktop)) void router.replace('/settings')
})
</script>

<template>
  <div class="page">
    <PageHeader :title="t('settings.desktop.title')" />
    <PageSheet v-if="desktop.available" id="desktop" :label="t('settings.desktop.title')" padded><DesktopOptions /></PageSheet>
  </div>
</template>
