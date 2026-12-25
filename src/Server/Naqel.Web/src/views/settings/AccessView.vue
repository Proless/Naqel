<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import ApiKeys from '../../components/access/ApiKeys.vue'
import PasswordSettings from '../../components/access/PasswordSettings.vue'
import PageHeader from '../../components/layout/PageHeader.vue'
import PageSheet from '../../components/common/PageSheet.vue'

const { t } = useI18n()

// Who may use the server: its password and API keys, which the desktop app's own API, for its window only, doesn't have
</script>

<template>
  <div class="page">
    <PageHeader :title="t('nav.access')" />
    <PageSheet id="password" :title="t('access.password.title')" padded>
      <PasswordSettings />
    </PageSheet>
    <PageSheet id="keys" :title="t('access.keys.title')" :description="t('access.keys.description')" padded>
      <ApiKeys />
    </PageSheet>
  </div>
</template>
