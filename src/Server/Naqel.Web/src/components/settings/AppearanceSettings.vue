<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { NaqelError } from '../../api/client'
import FieldGroup from '../common/FieldGroup.vue'
import { useAppearance } from '../../composables/useAppearance'
import { designs } from '../../designs'
import type { Appearance, Scheme } from '../../lib/appearance'

// The design the UI is drawn in, and light, dark or as the system is: Naqel's settings, so the choice shows
// in every browser and the desktop app's window. Each takes effect as it's chosen.
const { appearance, ready, choose } = useAppearance()
const toast = useToast()
const { t } = useI18n()

const designItems = computed(() =>
  designs.map((design) => ({ value: design.id, label: t(`designs.${design.id}.name`), description: t(`designs.${design.id}.description`) })),
)
const schemes = computed<{ value: Scheme; label: string }[]>(() => [
  { value: 'System', label: t('appearance.system') },
  { value: 'Light', label: t('appearance.light') },
  { value: 'Dark', label: t('appearance.dark') },
])
const swatchesOf = (id: string) => designs.find((design) => design.id === id)?.swatches ?? []

async function pick(change: Partial<Appearance>): Promise<void> {
  try {
    await choose(change)
  } catch (error) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('appearance.failed'), description: error instanceof NaqelError ? error.message : String(error) })
  }
}
</script>

<template>
  <div v-if="!ready" class="skeleton" aria-busy="true" :aria-label="t('appearance.loading')">
    <USkeleton class="h-16 w-full" />
    <USkeleton class="h-16 w-full" />
  </div>
  <FieldGroup v-else layout="rows" data-testid="appearance">
    <UFormField class="field" :label="t('appearance.design')">
      <URadioGroup
        :model-value="appearance.design"
        :items="designItems"
        :aria-label="t('appearance.design')"
        variant="card"
        :ui="{ fieldset: 'grid gap-2 sm:grid-cols-2' }"
        @update:model-value="(design) => pick({ design: String(design) })"
      >
        <template #label="{ item }">
          <span class="design">
            <span class="design__swatches" aria-hidden="true">
              <span v-for="(colour, index) in swatchesOf(String(item.value))" :key="index" class="design__swatch" :style="{ background: colour }" />
            </span>
            {{ item.label }}
          </span>
        </template>
      </URadioGroup>
    </UFormField>
    <UFormField class="field" :label="t('appearance.scheme')">
      <URadioGroup
        :model-value="appearance.scheme"
        :items="schemes"
        :aria-label="t('appearance.scheme')"
        orientation="horizontal"
        class="pt-1.5"
        @update:model-value="(scheme) => pick({ scheme: scheme as Scheme })"
      />
    </UFormField>
  </FieldGroup>
</template>

<style scoped>
.skeleton {
  display: flex;
  flex-direction: column;
  gap: var(--space-6);
}
.design {
  display: inline-flex;
  align-items: center;
  gap: var(--space-2);
}
.design__swatches {
  display: inline-flex;
  overflow: hidden;
  border: var(--line-thin) solid var(--color-border-strong);
  border-radius: var(--radius-sm);
}
.design__swatch {
  width: var(--mark-lg);
  height: var(--icon-md);
}
</style>
