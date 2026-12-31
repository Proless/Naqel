<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import logo from '../../assets/logo.svg'
import { transferTypes, typeLooks } from '../../lib/transfers'
import { useDesktop } from '../../stores/desktop'
import NewTransferBar from './NewTransferBar.vue'

// While there are no transfers at all: where to start one, unless the page has its own button for it (bar), and what
// each type of transfer goes from and to
defineProps<{ bar?: boolean }>()
const desktop = useDesktop()
const { t } = useI18n()
const start = ref<{ focus(): void } | null>(null)
defineExpose({ focus: () => start.value?.focus() })

const files = computed(() => t(desktop.available ? 'transfers.first.filesOfComputer' : 'transfers.first.files'))
const ways = computed(() => ({
  download: { from: t('transfers.first.link'), to: t('transfers.first.location') },
  // The computer's files going to a location are a copy, as the app reads them itself
  upload: desktop.available ? { from: files.value, to: t('transfers.first.toLink') } : { from: t('transfers.first.filesOfDevice'), to: t('transfers.first.toLocationOrLink') },
  copy: { from: files.value, to: t('transfers.first.otherLocation') },
  move: { from: t('transfers.first.files'), to: t('transfers.first.otherLocation') },
}))
</script>

<template>
  <section class="first" :aria-label="t('transfers.first.title')" data-testid="first-run">
    <div class="first__content">
      <img :src="logo" alt="" class="first__logo" />
      <div class="first__words">
        <h2 class="first__title headline">{{ t('transfers.first.title') }}</h2>
        <p class="first__description">{{ t('transfers.first.description') }}</p>
      </div>
      <NewTransferBar v-if="bar" ref="start" class="first__bar" />
      <ul class="first__types">
        <li v-for="type in transferTypes" :key="type" class="first__type">
          <UIcon :name="typeLooks[type].icon" class="first__icon" aria-hidden="true" />
          <span class="first__name">{{ typeLooks[type].label }}</span>
          <span class="first__way">
            <span>{{ ways[type].from }}</span>
            <span class="first__to"><UIcon name="i-lucide-arrow-right" class="first__arrow rtl:-scale-x-100" aria-hidden="true" /> {{ ways[type].to }}</span>
          </span>
        </li>
      </ul>
    </div>
  </section>
</template>

<style scoped>
.first {
  container: first / inline-size;
  display: grid;
  align-items: center;
  justify-items: center;
  min-height: var(--first-height);
  padding: var(--space-8) var(--space-6);
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-lg);
  background: var(--color-surface-raised);
  box-shadow: var(--shadow-md);
}
.first__content {
  display: flex;
  flex-direction: column;
  gap: var(--space-6);
  width: 100%;
  max-width: var(--first-width);
}
.first__logo {
  width: var(--tile-lg);
  height: var(--tile-lg);
}
.first__words {
  display: flex;
  flex-direction: column;
  gap: var(--space-1);
}
.first__title {
  font-size: var(--text-3xl);
}
.first__description {
  color: var(--color-text-muted);
  font-size: var(--text-base);
}
.first__bar {
  margin-bottom: 0;
}
.first__types {
  border-block: var(--line-thin) solid var(--color-divider);
}
.first__type {
  display: grid;
  grid-template-columns: var(--icon-lg) var(--col-type) minmax(0, 1fr);
  align-items: center;
  gap: var(--space-0-5) var(--space-3);
  padding-block: var(--space-3);
}
.first__type + .first__type {
  border-top: var(--line-thin) solid var(--color-divider);
}
.first__icon {
  color: var(--color-accent-strong);
  font-size: var(--icon-lg);
}
.first__name {
  font-weight: var(--weight-semibold);
}
.first__way,
.first__to {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-0-5) var(--space-2);
  color: var(--color-text-muted);
}
.first__arrow {
  flex: none;
  font-size: var(--icon-sm);
}
@media (max-width: 639px) {
  .first {
    min-height: 0;
    padding: var(--space-6) var(--space-4);
  }
}
@container first (max-width: 639px) {
  .first__title {
    font-size: var(--text-2xl);
  }
  .first__type {
    grid-template-columns: var(--icon-lg) minmax(0, 1fr);
  }
  .first__way {
    grid-column: 2;
    font-size: var(--text-sm);
  }
}
</style>
