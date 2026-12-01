<script setup lang="ts">
import { CircleAlert, Eye, EyeOff } from 'lucide-vue-next'
import { computed, ref, useId } from 'vue'

// A text field with its label above, help below, and an error tied to it for screen readers
const props = defineProps<{
  label: string
  type?: 'text' | 'password' | 'url'
  help?: string
  error?: string | null
  autocomplete?: string
  placeholder?: string
  autofocus?: boolean
}>()
const model = defineModel<string>({ default: '' })
const emit = defineEmits<{ blur: [] }>()

const id = useId()
const shown = ref(false)
const type = computed(() => (props.type === 'password' && shown.value ? 'text' : (props.type ?? 'text')))
const describedBy = computed(() => [props.error ? `${id}-error` : null, props.help ? `${id}-help` : null].filter(Boolean).join(' ') || undefined)
</script>

<template>
  <div class="field">
    <label class="field__label" :for="id">{{ label }}</label>
    <div class="field__control" :class="{ 'field__control--error': error }">
      <input
        :id="id"
        v-model="model"
        class="field__input"
        :type="type"
        :autocomplete="autocomplete"
        :placeholder="placeholder"
        :autofocus="autofocus"
        :aria-invalid="error ? true : undefined"
        :aria-describedby="describedBy"
        @blur="emit('blur')"
      />
      <button
        v-if="props.type === 'password'"
        type="button"
        class="field__reveal"
        :aria-label="shown ? 'Hide password' : 'Show password'"
        :aria-pressed="shown"
        @click="shown = !shown"
      >
        <EyeOff v-if="shown" aria-hidden="true" />
        <Eye v-else aria-hidden="true" />
      </button>
    </div>
    <p v-if="error" :id="`${id}-error`" class="field__error"><CircleAlert aria-hidden="true" />{{ error }}</p>
    <p v-if="help" :id="`${id}-help`" class="field__help">{{ help }}</p>
  </div>
</template>

<style scoped>
.field {
  display: flex;
  flex-direction: column;
  gap: var(--space-1);
}
.field__label {
  font-weight: var(--weight-medium);
}
.field__control {
  display: flex;
  align-items: center;
  height: var(--control-md);
  border: 1px solid var(--color-border-strong);
  border-radius: var(--radius-md);
  background: var(--color-bg);
  transition: border-color var(--duration-fast) var(--ease-out);
}
.field__control:focus-within {
  border-color: var(--color-accent);
  box-shadow: 0 0 0 3px var(--color-focus-ring);
}
.field__control--error {
  border-color: var(--color-danger);
}
.field__input {
  flex: 1;
  min-width: 0;
  height: 100%;
  padding: 0 var(--space-3);
  border: 0;
  background: transparent;
  font-size: var(--text-sm);
}
.field__input:focus-visible {
  box-shadow: none;
}
.field__input::placeholder {
  color: var(--color-text-subtle);
}
.field__reveal {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: var(--control-md);
  height: 100%;
  border: 0;
  background: transparent;
  color: var(--color-text-muted);
  cursor: pointer;
  border-radius: 0 var(--radius-md) var(--radius-md) 0;
}
.field__reveal svg {
  width: 16px;
  height: 16px;
}
.field__help {
  font-size: var(--text-xs);
  color: var(--color-text-muted);
}
.field__error {
  display: flex;
  align-items: center;
  gap: var(--space-1);
  font-size: var(--text-xs);
  color: var(--color-danger);
}
.field__error svg {
  width: 14px;
  height: 14px;
  flex: none;
}
/* iOS zooms into fields with text under 16px */
@media (max-width: 639px) {
  .field__input {
    font-size: var(--text-base);
  }
}
</style>
