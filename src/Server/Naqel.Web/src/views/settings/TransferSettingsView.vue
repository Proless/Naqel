<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import PageSheet from '../../components/common/PageSheet.vue'
import PageHeader from '../../components/layout/PageHeader.vue'
import DestinationRules from '../../components/settings/DestinationRules.vue'
import ResolverOrder from '../../components/settings/ResolverOrder.vue'
import TransferSettings from '../../components/settings/TransferSettings.vue'

// How transfers run, the rules for where they go, and the order in which the resolvers are asked
const { t } = useI18n()
</script>

<template>
  <div class="page">
    <PageHeader :title="t('nav.transfers')" />
    <PageSheet id="transfers" :label="t('nav.transfers')" padded><TransferSettings /></PageSheet>
    <PageSheet id="rules" :title="t('settings.rules.title')" :description="t('settings.rules.description')" padded><DestinationRules /></PageSheet>
    <PageSheet id="resolvers" :title="t('settings.resolvers.title')" :description="t('settings.resolvers.description')" padded><ResolverOrder /></PageSheet>
  </div>
</template>
