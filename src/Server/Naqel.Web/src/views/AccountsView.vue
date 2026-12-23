<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useToast } from '@nuxt/ui/composables'
import { computed, onMounted, ref } from 'vue'
import { NaqelError, wasCutOff } from '../api/client'
import ConfirmDialog from '../components/common/ConfirmDialog.vue'
import ItemList from '../components/common/ItemList.vue'
import ItemRow from '../components/common/ItemRow.vue'
import PageHeader from '../components/layout/PageHeader.vue'
import { useQuestions } from '../stores/questions'
import { useAccounts, type AccountInfo, type ServiceInfo } from '../stores/accounts'

// The accounts the plugins sign in with: those signed in to, to sign out of, and the services
// the plugins can sign in to. Signing in asks its questions in the questions' dialog, and lasts until they're answered.
const accounts = useAccounts()
const questions = useQuestions()
const toast = useToast()
const { t } = useI18n()

const messageOf = (failure: unknown) => (failure instanceof NaqelError ? failure.message : String(failure))
const error = ref<string | null>(null)
async function load(): Promise<void> {
  error.value = null
  try {
    await accounts.load()
  } catch (failure) {
    error.value = messageOf(failure)
  }
}
onMounted(load)

const subtitle = computed(() =>
  accounts.loaded && accounts.all.length > 0 ? t('accounts.count', { count: accounts.all.length }) : undefined,
)

function signedInText(service: ServiceInfo): string {
  const count = accounts.all.filter((account) => account.service === service.service).length
  return t('accounts.signedInCount', { count })
}

const signingIn = ref(new Set<string>())
async function signIn(service: ServiceInfo): Promise<void> {
  signingIn.value.add(service.service)
  try {
    const account = await accounts.signIn(service.service)
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('accounts.signedInTo', { service: service.title, account: account.name }) })
  } catch (failure) {
    // The user can take longer on the service's page than a proxy lets a quiet request last: signing in goes on while its
    // question waits, and the account is listed once it's there
    if (wasCutOff(failure) && questions.waiting.some((question) => question.request.jobId === null && question.pluginId === service.pluginId)) return
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('accounts.signInFailed', { service: service.title }), description: messageOf(failure) })
  } finally {
    signingIn.value.delete(service.service)
  }
}

const leaving = ref<AccountInfo | null>(null)
const leaveOpen = ref(false)
function askSignOut(account: AccountInfo): void {
  leaving.value = account
  leaveOpen.value = true
}
</script>

<template>
  <div class="page">
    <PageHeader :title="t('nav.accounts')" :subtitle="subtitle" />

    <div class="pair">
      <section>
        <h2 class="heading">{{ t('accounts.signedIn') }}</h2>
        <ItemList :label="t('nav.accounts')" :loaded="accounts.loaded" :count="accounts.all.length" :error="error" data-testid="accounts" @retry="load">
          <ItemRow
            v-for="account in accounts.all"
            :key="`${account.service}/${account.id}`"
            icon="i-lucide-user-round"
            :title="account.name"
            :data-account="`${account.service}/${account.id}`"
          >
            <template #badges>
              <UBadge color="neutral" variant="soft" class="rounded-full">{{ accounts.titleOf(account.service) }}</UBadge>
            </template>
            <span v-if="account.id !== account.name">{{ account.id }}</span>
            <template #actions>
              <AppButton kind="secondary" icon="i-lucide-log-out" :ui="{ leadingIcon: 'rtl:-scale-x-100' }" :aria-label="t('accounts.signOutOf', { name: account.name })" @click="askSignOut(account)">{{ t('accounts.signOut') }}</AppButton>
            </template>
          </ItemRow>
          <template #empty>
            <UEmpty
              icon="i-lucide-user-round"
              :title="t('accounts.empty.title')"
              :description="t('accounts.empty.description')"
              variant="naked"
              class="py-10"
            />
          </template>
        </ItemList>
      </section>
      <section>
        <h2 class="heading">{{ t('accounts.signInToService') }}</h2>
        <ItemList :label="t('accounts.services')" :loaded="accounts.loaded" :count="accounts.services.length" data-testid="services">
          <ItemRow v-for="service in accounts.services" :key="service.service" icon="i-lucide-key-round" :title="accounts.titleOf(service.service)" :data-service="service.service">
            <span>{{ signedInText(service) }}</span>
            <template #actions>
              <AppButton icon="i-lucide-log-in" :ui="{ leadingIcon: 'rtl:-scale-x-100' }" :loading="signingIn.has(service.service)" :aria-label="t('accounts.signInTo', { service: service.title })" @click="signIn(service)">{{ t('accounts.signIn') }}</AppButton>
            </template>
          </ItemRow>
          <template #empty>
            <UEmpty
              icon="i-lucide-key-round"
              :title="t('accounts.noServices.title')"
              :description="t('accounts.noServices.description')"
              :actions="[{ label: t('accounts.noServices.plugins'), icon: 'i-lucide-puzzle', color: 'neutral', variant: 'outline', to: '/plugins' }]"
              variant="naked"
              class="py-10"
            />
          </template>
        </ItemList>
      </section>
    </div>

    <ConfirmDialog
      v-model:open="leaveOpen"
      :title="t('accounts.signOutTitle', { name: leaving?.name })"
      :description="t('accounts.signOutDescription')"
      :action="t('accounts.signOut')"
      danger
      :run="() => accounts.signOut(leaving!)"
    />
  </div>
</template>

<style scoped>
.page {
  max-width: var(--content-max-width);
}
.heading {
  margin-bottom: var(--space-3);
  font-size: var(--text-base);
  font-weight: var(--weight-semibold);
}
.pair {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: var(--space-8);
  align-items: start;
}
@media (max-width: 1023px) {
  .pair {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
