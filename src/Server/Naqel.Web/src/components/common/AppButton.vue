<script setup lang="ts">
import { computed } from 'vue'

// A button by its role, so the same role looks the same everywhere: primary, the main action of a page or a dialog;
// secondary, the others beside it; attention, what a transfer or the server needs the user to do; quiet, an icon or an
// action in a row or a bar; danger, confirming what can't be undone; danger-quiet, offering it; link and accent-link,
// inside text. Everything else is Nuxt UI's button's.
defineOptions({ inheritAttrs: false })
const props = withDefaults(defineProps<{ kind?: 'primary' | 'secondary' | 'attention' | 'quiet' | 'danger' | 'danger-quiet' | 'link' | 'accent-link' }>(), {
  kind: 'primary',
})

const looks = {
  primary: { color: 'primary', variant: 'solid' },
  secondary: { color: 'neutral', variant: 'outline' },
  attention: { color: 'error', variant: 'solid' },
  quiet: { color: 'neutral', variant: 'ghost' },
  danger: { color: 'error', variant: 'solid' },
  'danger-quiet': { color: 'error', variant: 'soft' },
  link: { color: 'neutral', variant: 'link' },
  'accent-link': { color: 'primary', variant: 'link' },
} as const
const look = computed(() => looks[props.kind])
</script>

<template>
  <UButton v-bind="$attrs" :color="look.color" :variant="look.variant">
    <template v-for="(_, name) in $slots" #[name]="scope">
      <slot :name="name" v-bind="scope ?? {}" />
    </template>
  </UButton>
</template>
