<script setup lang="ts">
import { ref } from 'vue'

// A password field with a button that shows what's typed; its label comes from the UFormField around it
defineProps<{ autocomplete?: string; autofocus?: boolean; placeholder?: string }>()
const model = defineModel<string>({ default: '' })
const emit = defineEmits<{ blur: [] }>()
const shown = ref(false)
</script>

<template>
  <UInput
    v-model="model"
    :type="shown ? 'text' : 'password'"
    :autocomplete="autocomplete"
    :autofocus="autofocus"
    :placeholder="placeholder"
    class="w-full"
    :ui="{ trailing: 'pe-1' }"
    @blur="emit('blur')"
  >
    <template #trailing>
      <UButton
        color="neutral"
        variant="link"
        size="sm"
        :icon="shown ? 'i-lucide-eye-off' : 'i-lucide-eye'"
        :aria-label="shown ? 'Hide password' : 'Show password'"
        :aria-pressed="shown"
        @click="shown = !shown"
      />
    </template>
  </UInput>
</template>
