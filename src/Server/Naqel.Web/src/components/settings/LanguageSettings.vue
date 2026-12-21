<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { NaqelError } from '../../api/client'
import FieldGroup from '../common/FieldGroup.vue'
import { useLanguage } from '../../composables/useLanguage'
import { languages, supportedLanguages } from '../../i18n'

// The language Naqel speaks: one of Naqel's settings, so the choice shows in every browser and the desktop
// app's window; or the browser's. Each language is named in its own words, so it can be found whatever is supportedLanguages now.
const { t } = useI18n()
const toast = useToast()
const { selected, browserLanguage, ready, setLanguage } = useLanguage()
const BROWSER = '__browser__'

const items = computed(() => [
  { label: t('settings.language.browser', { language: languages[browserLanguage.value].name }), value: BROWSER },
  ...supportedLanguages.map((language) => ({ label: languages[language].name, value: language, lang: language })),
])
const value = computed(() => (selected.value && supportedLanguages.some((language) => language === selected.value) ? selected.value : BROWSER))

async function pick(language: string): Promise<void> {
  try {
    await setLanguage(language === BROWSER ? null : language)
  } catch (error) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('settings.language.failed'), description: error instanceof NaqelError ? error.message : String(error) })
  }
}
</script>

<template>
  <div v-if="!ready" aria-busy="true"><USkeleton class="h-10 w-full sm:max-w-72" /></div>
  <FieldGroup v-else layout="rows">
    <UFormField class="field" :label="t('settings.language.label')" data-testid="language">
      <USelect :model-value="value" :items="items" class="w-full sm:max-w-72" @update:model-value="(language) => pick(String(language))" />
    </UFormField>
  </FieldGroup>
</template>
