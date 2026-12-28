<script setup lang="ts">
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useFitting } from '../../composables/useFitting'
import { useNewDrop } from '../../composables/useNewDrop'
import { useNewTransfer } from '../../stores/new-transfer'
import NewDestination from './NewDestination.vue'
import NewFilesMenu from './NewFilesMenu.vue'

// Where a new transfer starts: what it's from, links pasted, typed or dropped here, or files chosen, and where it goes.
// Anything it's from opens the panel in its place, for how it's done
const draft = useNewTransfer()
const { over, onPaste, dropTarget } = useNewDrop()
const { t } = useI18n()
const button = ref<{ $el: HTMLElement } | null>(null)
const input = ref<HTMLInputElement | null>(null)
const hint = useFitting(() => input.value, () => [t('transfers.adding.paste'), t('transfers.adding.pasteOnly')])
defineExpose({ focus: () => button.value?.$el.focus({ preventScroll: true }) })
</script>

<template>
  <div class="new-bar">
    <form class="new-bar__form" :class="{ 'new-bar__form--over': over }" v-on="dropTarget" @submit.prevent="draft.start()">
      <label class="new-bar__from">
        <span class="new-bar__caption">{{ t('transfers.adding.from') }}</span>
        <input ref="input" v-model="draft.text" dir="auto" type="text" autocomplete="off" spellcheck="false" class="new-bar__input" :placeholder="hint" @paste="onPaste" />
      </label>
      <NewFilesMenu class="new-bar__files" />
      <span class="new-bar__arrow" aria-hidden="true"><span><UIcon name="i-lucide-arrow-right" class="rtl:-scale-x-100" /></span></span>
      <NewDestination bar class="new-bar__to" />
      <AppButton ref="button" type="submit" size="xl" icon="i-lucide-plus" class="new-bar__button" data-testid="new-transfer">{{ t('transfers.new') }}</AppButton>
    </form>
  </div>
</template>

<style scoped>
.new-bar {
  container: new-bar / inline-size;
  margin-bottom: var(--space-4);
}
.new-bar__form {
  display: flex;
  align-items: stretch;
  min-height: var(--new-bar-height);
  padding-inline: var(--space-4) var(--space-2);
  border: var(--line-thin) solid var(--color-border-field);
  border-radius: var(--radius-lg);
  background: var(--color-surface-raised);
  box-shadow: var(--shadow-sm);
  transition:
    border-color var(--duration-fast) var(--ease-out),
    box-shadow var(--duration-fast) var(--ease-out);
}
.new-bar__form:has(.new-bar__input:focus),
.new-bar__form--over {
  border-color: var(--color-accent);
  box-shadow: 0 0 0 var(--ring-width) var(--color-accent-soft);
}
.new-bar__form--over {
  border-style: dashed;
}
.new-bar__from {
  display: flex;
  flex: 1;
  flex-direction: column;
  justify-content: center;
  gap: var(--space-0-5);
  min-width: var(--new-from-min-width);
  margin-inline-end: var(--space-2);
  cursor: text;
}
.new-bar__caption {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
  font-weight: var(--weight-medium);
  line-height: var(--leading-tight);
}
.new-bar__input {
  width: 100%;
  border: 0;
  outline: none;
  background: transparent;
  color: var(--color-text);
  font-size: var(--text-base);
}
.new-bar__input::placeholder {
  color: var(--color-text-subtle);
}
.new-bar__files,
.new-bar__button {
  align-self: center;
}
/* Its words keep their one line; where it goes gives way */
.new-bar__button {
  flex: none;
  white-space: nowrap;
}
/* On the line between where from and where to */
.new-bar__arrow {
  position: relative;
  display: flex;
  flex: none;
  align-items: center;
  justify-content: center;
  width: var(--tile-sm);
  margin-inline: var(--space-3) 0;
}
.new-bar__arrow::before {
  position: absolute;
  inset-block: 0;
  inset-inline-start: 50%;
  border-inline-start: var(--line-thin) solid var(--color-border);
  content: '';
}
.new-bar__arrow > span {
  position: relative;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: var(--tile-sm);
  height: var(--tile-sm);
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-full);
  background: var(--color-surface-strip);
  color: var(--color-accent-strong);
  font-size: var(--icon-sm);
}
.new-bar__to {
  flex: 0 1 var(--new-to-width);
  min-width: 0;
  margin-inline-end: var(--space-2);
}
@container new-bar (max-width: 799px) {
  .new-bar__to {
    flex-basis: calc(var(--new-to-width) * 0.8);
  }
}
</style>
