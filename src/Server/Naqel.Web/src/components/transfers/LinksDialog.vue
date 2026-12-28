<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import type { LinkGroup, TransferLink } from '../../lib/links'

// The links of a transfer, from the one it was added with to those its files are downloaded from, each to be copied, and the
// direct ones of several files together, such as for another program
const open = defineModel<boolean>('open', { default: false })
const props = defineProps<{ groups: readonly LinkGroup[] }>()
const emit = defineEmits<{ copy: [links: string[]] }>()
const { t } = useI18n()

const direct = computed(() => props.groups.flatMap((group) => group.links.filter((link) => link.kind === 'direct').map(({ link }) => link)))

function kindOf({ link, kind }: TransferLink): string {
  if (kind === 'original') return t('transfers.links.original')
  if (kind === 'direct') return t('transfers.links.direct')
  return kind === 'magnet' ? t('transfers.magnetLink') : t('transfers.links.via', { host: new URL(link).host })
}
</script>

<template>
  <AppDialog v-model:open="open" size="lg" :title="t('transfers.details.copyLink')" :description="t('transfers.links.description')">
    <template #body>
      <section v-for="(group, index) in groups" :key="index" class="group">
        <h3 v-if="group.name" class="group__name"><bdi>{{ group.name }}</bdi></h3>
        <ul>
          <li v-for="link in group.links" :key="link.link" class="link">
            <div class="link__text">
              <span class="link__kind">{{ kindOf(link) }}</span>
              <span class="link__address line-clamp-2" :title="link.link" dir="ltr">{{ link.link }}</span>
            </div>
            <AppButton kind="secondary" square icon="i-lucide-copy" :aria-label="t('transfers.links.copy', { link: link.link })" :title="t('transfers.details.copyLink')" @click="emit('copy', [link.link])" />
          </li>
        </ul>
      </section>
    </template>
    <template v-if="direct.length > 1" #footer>
      <AppButton kind="primary" icon="i-lucide-copy" class="ms-auto" @click="emit('copy', direct)">{{ t('transfers.links.copyAllDirect') }}</AppButton>
    </template>
  </AppDialog>
</template>

<style scoped>
.group + .group {
  margin-top: var(--space-4);
}
.group__name {
  font-size: var(--text-md);
  font-weight: var(--weight-semibold);
  overflow-wrap: anywhere;
}
.link {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  padding-block: var(--space-2);
}
.link + .link {
  border-top: var(--line-thin) solid var(--color-divider);
}
.link__text {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-width: 0;
}
.link__kind {
  font-size: var(--text-md);
  font-weight: var(--weight-medium);
}
.link__address {
  color: var(--color-text-muted);
  font-size: var(--text-sm);
  overflow-wrap: anywhere;
}
[dir='rtl'] .link__address {
  text-align: end;
}
</style>
