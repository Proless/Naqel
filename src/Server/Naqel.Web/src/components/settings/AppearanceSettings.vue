<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { NaqelError } from '../../api/client'
import { useAppearance } from '../../composables/useAppearance'
import { designs } from '../../designs'
import type { Appearance, Scheme } from '../../lib/appearance'

// The design the UI is drawn in, and light, dark or as the system is (ADR-0026): Naqel's settings, so the choice shows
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
  <div v-else class="appearance" data-testid="appearance">
    <URadioGroup
      :model-value="appearance.design"
      :items="designItems"
      :legend="t('appearance.design')"
      variant="card"
      :ui="{ fieldset: 'gap-2', legend: 'mb-2 font-medium' }"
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
    <URadioGroup
      :model-value="appearance.scheme"
      :items="schemes"
      :legend="t('appearance.scheme')"
      orientation="horizontal"
      :ui="{ legend: 'mb-2 font-medium' }"
      @update:model-value="(scheme) => pick({ scheme: scheme as Scheme })"
    />
  </div>
</template>

<style scoped>
.appearance,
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
