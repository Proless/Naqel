<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import logo from '../../assets/logo.svg'

// Naqel's mark, three bars filling up, with its name beside it, or alone where there's little room; what's around it
// names it for screen readers there
defineProps<{ markOnly?: boolean }>()
const { t } = useI18n()
</script>

<template>
  <span class="logo">
    <img :src="logo" alt="" class="logo__mark" />
    <span v-if="!markOnly" class="logo__name headline">{{ t('app.name') }}</span>
  </span>
</template>

<style scoped>
.logo {
  display: inline-flex;
  align-items: center;
  gap: var(--space-3);
}
.logo__mark {
  flex: none;
  width: var(--control-sm);
  height: var(--control-sm);
}
.logo__name {
  font-size: var(--text-xl);
}
</style>
