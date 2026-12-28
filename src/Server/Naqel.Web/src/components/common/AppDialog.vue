<script setup lang="ts">
import { computed } from 'vue'
import { useOpenDialog } from '../../composables/useOpenDialogs'

// A dialog by its size, so dialogs of a kind are as wide as each other: small for a prompt or a confirmation,
// medium, large for a form of two columns, and wide for two panes or a catalog. Everything else is Nuxt UI's modal's. While
// it's open, the notices keep off it, and it lies over what was open before.
defineOptions({ inheritAttrs: false })
const props = withDefaults(defineProps<{ size?: 'sm' | 'md' | 'lg' | 'xl' }>(), { size: 'md' })
const open = defineModel<boolean>('open', { default: false })
const opened = useOpenDialog(() => open.value)
const widths = { sm: 'sm:max-w-md', md: 'sm:max-w-lg', lg: 'sm:max-w-2xl', xl: 'sm:max-w-4xl' } as const
const ui = computed(() => ({ content: widths[props.size] }))
</script>

<template>
  <UModal :key="opened" v-bind="$attrs" v-model:open="open" :ui="ui">
    <template v-for="(_, name) in $slots" #[name]="scope">
      <slot :name="name" v-bind="scope ?? {}" />
    </template>
  </UModal>
</template>
