<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { translatePlugin } from '../../i18n/plugins'
import { usePlugins } from '../../stores/plugins'

// The plugins with a settings page of their own, each a link to it, by name: on Plugins' page in Settings on a narrow
// screen, where the settings' menu is a row of tabs without them.
const plugins = usePlugins()
const { t } = useI18n()
</script>

<template>
  <ul v-if="plugins.withSettings.length > 0" class="list">
    <li v-for="plugin in plugins.withSettings" :key="plugin.id">
      <ULink :to="`/settings/plugins/${encodeURIComponent(plugin.id)}`" class="link">
        <span class="link__text">
          <span class="link__name">{{ plugin.name }}</span>
          <span v-if="plugin.description" class="link__description">{{ translatePlugin(plugin.id, 'description', plugin.description) }}</span>
        </span>
        <UIcon name="i-lucide-chevron-right" class="link__icon rtl:-scale-x-100" />
      </ULink>
    </li>
  </ul>
  <p v-else class="none">{{ t('settings.pluginSettings.none') }}</p>
</template>

<style scoped>
.list {
  display: flex;
  flex-direction: column;
}
.list > li + li {
  border-top: var(--line-thin) solid var(--color-border);
}
.link {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  padding-block: var(--space-3);
  color: var(--color-text);
}
.link__text {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-width: 0;
}
.link__name {
  font-weight: var(--weight-semibold);
}
.link__description,
.none {
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.link__icon {
  flex-shrink: 0;
  color: var(--color-text-muted);
}
</style>
