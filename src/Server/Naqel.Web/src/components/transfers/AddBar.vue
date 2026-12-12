<script setup lang="ts">
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'

// The quick way to add: paste or drop links here; the dialog opens with them, to choose where they go
const emit = defineEmits<{ add: [links: string] }>()
const { t } = useI18n()
const text = ref('')
const over = ref(false)

function submit(): void {
  if (text.value.trim()) {
    emit('add', text.value)
    text.value = ''
  }
}

function onPaste(event: ClipboardEvent): void {
  const pasted = event.clipboardData?.getData('text/plain') ?? ''
  // Several links go straight to the dialog
  if (/\s/.test(pasted.trim())) {
    event.preventDefault()
    emit('add', pasted)
  }
}

function onDrop(event: DragEvent): void {
  over.value = false
  const dropped = event.dataTransfer?.getData('text/uri-list') || event.dataTransfer?.getData('text/plain') || ''
  if (dropped.trim()) {
    emit('add', dropped)
  }
}
</script>

<template>
  <form
    class="add-bar"
    :class="{ 'add-bar--over': over }"
    @submit.prevent="submit"
    @dragover.prevent="over = true"
    @dragleave="over = false"
    @drop.prevent="onDrop"
  >
    <UIcon name="i-lucide-feather" class="add-bar__icon" aria-hidden="true" />
    <input
      dir="auto"
      v-model="text"
      class="add-bar__input"
      type="text"
      :aria-label="t('transfers.addBar.label')"
      :placeholder="t('transfers.addBar.placeholder')"
      @paste="onPaste"
    />
    <AppButton kind="secondary" type="submit" :disabled="!text.trim()">{{ t('transfers.addBar.add') }}</AppButton>
  </form>
</template>

<style scoped>
/* A slip to write a link on: a copper edge, a quill, and a ruled line it's written on */
.add-bar {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  margin-bottom: var(--space-5);
  padding-block: var(--space-2);
  padding-inline: var(--space-4) var(--space-2);
  border: var(--line-thin) solid var(--color-border);
  border-inline-start: var(--line-thick) solid var(--color-accent);
  border-radius: var(--radius-md);
  background: var(--color-surface-raised);
  box-shadow: var(--shadow-sm);
  transition:
    border-color var(--duration-fast) var(--ease-out),
    box-shadow var(--duration-fast) var(--ease-out);
}
.add-bar:focus-within,
.add-bar--over {
  border-color: var(--color-accent);
  box-shadow: 0 0 0 var(--ring-width) var(--color-accent-soft);
}
.add-bar--over {
  border-style: dashed;
}
.add-bar__icon {
  flex: none;
  color: var(--color-accent-strong);
  font-size: var(--icon-md);
}
.add-bar__input {
  flex: 1;
  min-width: 0;
  height: var(--control-md);
  border: 0;
  border-bottom: var(--line-thin) solid var(--color-list-rule);
  outline: none;
  background: transparent;
  color: var(--color-text);
  font-family: var(--font-numeric);
  font-stretch: var(--font-numeric-stretch);
  font-size: var(--text-xs);
}
.add-bar__input::placeholder {
  color: var(--color-text-subtle);
  font-family: var(--font-body);
  font-size: var(--text-sm);
  font-style: italic;
}
@media (max-width: 639px) {
  .add-bar__input {
    font-size: var(--text-base);
  }
}
</style>
