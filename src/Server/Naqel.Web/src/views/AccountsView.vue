<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { computed, onMounted, ref } from 'vue'
import { NaqelError } from '../api/client'
import ConfirmDialog from '../components/common/ConfirmDialog.vue'
import ItemList from '../components/common/ItemList.vue'
import ItemRow from '../components/common/ItemRow.vue'
import PageHeader from '../components/layout/PageHeader.vue'
import { useAccounts, type AccountInfo, type ServiceInfo } from '../stores/accounts'

// The accounts plugins sign in with, as the desktop's Accounts: those signed in to, to sign out of, and the services
// the plugins can sign in to. Signing in asks its questions in the questions' dialog, and lasts until they're answered.
const accounts = useAccounts()
const toast = useToast()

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
  accounts.loaded && accounts.all.length > 0 ? `${accounts.all.length} ${accounts.all.length === 1 ? 'account' : 'accounts'}` : undefined,
)

function signedInText(service: ServiceInfo): string {
  const count = accounts.all.filter((account) => account.service === service.service).length
  return count === 0 ? 'Not signed in' : `${count} ${count === 1 ? 'account' : 'accounts'} signed in`
}

const signingIn = ref(new Set<string>())
async function signIn(service: ServiceInfo): Promise<void> {
  signingIn.value.add(service.service)
  try {
    const account = await accounts.signIn(service.service)
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: `Signed in to ${service.title} as ${account.name}` })
  } catch (failure) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: `Couldn't sign in to ${service.title}`, description: messageOf(failure) })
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
    <PageHeader title="Accounts" :subtitle="subtitle" />

    <h2 class="heading">Signed in</h2>
    <ItemList label="Accounts" :loaded="accounts.loaded" :count="accounts.all.length" :error="error" data-testid="accounts" @retry="load">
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
          <UButton color="neutral" variant="outline" icon="i-lucide-log-out" :aria-label="`Sign out of ${account.name}`" @click="askSignOut(account)">Sign out</UButton>
        </template>
      </ItemRow>
      <template #empty>
        <UEmpty
          icon="i-lucide-user-round"
          title="No accounts yet"
          description="Sign in to a service below, so its plugin can download what needs an account."
          variant="naked"
          class="py-10"
        />
      </template>
    </ItemList>

    <h2 class="heading heading--spaced">Sign in to a service</h2>
    <ItemList label="Services" :loaded="accounts.loaded" :count="accounts.services.length" data-testid="services">
      <ItemRow v-for="service in accounts.services" :key="service.service" icon="i-lucide-key-round" :title="service.title" :data-service="service.service">
        <span>{{ signedInText(service) }}</span>
        <template #actions>
          <UButton icon="i-lucide-log-in" :loading="signingIn.has(service.service)" :aria-label="`Sign in to ${service.title}`" @click="signIn(service)">Sign in</UButton>
        </template>
      </ItemRow>
      <template #empty>
        <UEmpty
          icon="i-lucide-key-round"
          title="No service to sign in to"
          description="Plugins bring services that need an account, such as a cloud storage. Install them in Plugins."
          :actions="[{ label: 'Plugins', icon: 'i-lucide-puzzle', color: 'neutral', variant: 'outline', to: '/plugins' }]"
          variant="naked"
          class="py-10"
        />
      </template>
    </ItemList>

    <ConfirmDialog
      v-model:open="leaveOpen"
      :title="`Sign out of ${leaving?.name}?`"
      description="Naqel forgets this account and its credentials. Its plugin can't use it until you sign in again."
      action="Sign out"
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
.heading--spaced {
  margin-top: var(--space-8);
}
</style>
