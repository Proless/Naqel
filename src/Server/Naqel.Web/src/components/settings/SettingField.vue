<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { computed } from 'vue'
import PasswordInput from '../access/PasswordInput.vue'
import { choicesOf, chosenOf, type SettingDraft } from '../../lib/settings'

// A setting a plugin or a kind of storage defines, edited as its kind asks: text, a secret, a whole number, on or off,
// or one of its choices, by their titles and what there is to say about each, or several where it can have several; text or a secret of several lines, such as a private key, in a field of several. The error is the form's to show, after the field is left or the form sent.
const props = defineProps<{ draft: SettingDraft; error?: string | null }>()
const { t } = useI18n()
const emit = defineEmits<{ blur: [] }>()
const value = defineModel<string>({ required: true })

const definition = computed(() => props.draft.definition)
// A choice by its title, where it has one
const choices = computed(() => choicesOf(definition.value))
const several = computed({ get: () => chosenOf(value.value), set: (chosen: string[]) => (value.value = chosen.join(',')) })
const on = computed({ get: () => value.value === 'true', set: (checked: boolean) => (value.value = checked ? 'true' : 'false') })
const placeholder = computed(() =>
  definition.value.kind === 'Secret' && props.draft.isSet ? t('settingField.kept') : (definition.value.default ?? undefined),
)
</script>

<template>
  <USwitch
    v-if="definition.kind === 'Boolean'"
    v-model="on"
    :label="definition.title"
    :description="definition.description ?? undefined"
  />
  <UFormField
    v-else
    :label="definition.title"
    :required="definition.required"
    :help="definition.description ?? undefined"
    :error="error ?? undefined"
  >
    <UTextarea
      v-if="definition.multiline && (definition.kind === 'Text' || definition.kind === 'Secret')"
      v-model="value"
      dir="auto"
      autocomplete="off"
      spellcheck="false"
      :rows="4"
      autoresize
      :maxrows="12"
      :placeholder="placeholder"
      class="w-full"
      :ui="{ base: 'numeric' }"
      @blur="emit('blur')"
    />
    <PasswordInput v-else-if="definition.kind === 'Secret'" v-model="value" autocomplete="off" :placeholder="placeholder" @blur="emit('blur')" />
    <USelectMenu
      v-else-if="definition.kind === 'Choice' && definition.multiple"
      v-model="several"
      multiple
      value-key="value"
      :items="choices"
      :placeholder="t('settingField.none')"
      :search-input="{ placeholder: t('settingField.search') }"
      class="w-full"
      @blur="emit('blur')"
    />
    <USelect v-else-if="definition.kind === 'Choice'" v-model="value" :items="choices" class="w-full" @blur="emit('blur')" />
    <UInput
      dir="auto"
      v-else
      v-model="value"
      :inputmode="definition.kind === 'Number' ? 'numeric' : undefined"
      :placeholder="placeholder"
      class="w-full"
      @blur="emit('blur')"
    />
  </UFormField>
</template>
