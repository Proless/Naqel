<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { NaqelError } from '../../api/client'
import { useLanguage } from '../../composables/useLanguage'
import { languages, spoken } from '../../i18n'

// The language Naqel speaks (ADR-0027): one of Naqel's settings, so the choice shows in every browser and the desktop
// app's window; or the browser's. Each language is named in its own words, so it can be found whatever is spoken now.
const { t } = useI18n()
const toast = useToast()
const { chosen, browsers, ready, choose } = useLanguage()
const BROWSER = '__browser__'

const items = computed(() => [
  { label: t('settings.language.browser', { language: languages[browsers.value].name }), value: BROWSER },
  ...spoken.map((language) => ({ label: languages[language].name, value: language, lang: language })),
])
const value = computed(() => (chosen.value && spoken.some((language) => language === chosen.value) ? chosen.value : BROWSER))

async function pick(language: string): Promise<void> {
  try {
    await choose(language === BROWSER ? null : language)
  } catch (error) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('settings.language.failed'), description: error instanceof NaqelError ? error.message : String(error) })
  }
}
</script>

<template>
  <div v-if="!ready" aria-busy="true"><USkeleton class="h-10 w-full sm:max-w-72" /></div>
  <UFormField v-else :label="t('settings.language.label')" data-testid="language">
    <USelect :model-value="value" :items="items" class="w-full sm:max-w-72" @update:model-value="(language) => pick(String(language))" />
  </UFormField>
</template>
