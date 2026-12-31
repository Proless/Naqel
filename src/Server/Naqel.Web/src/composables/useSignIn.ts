import { useToast } from '@nuxt/ui/composables'
import { computed, ref } from 'vue'
import { wasCutOff, type TransferInfo } from '../api/client'
import { t } from '../i18n'
import { signInLink } from '../lib/transfers'
import { messageOf } from '../lib/errors'
import { useAccounts, websites, type AccountInfo } from '../stores/accounts'
import { usePrompts } from '../stores/prompts'
import { useResolvers } from '../stores/resolvers'

/**
 * Signs in to a service from anywhere in the UI, its plugin's prompt opening on the page, and says in a toast how it
 * went: from the accounts' page, or for a link or a transfer that needs an account.
 */
export function useSignIn() {
  const accounts = useAccounts()
  const resolvers = useResolvers()
  const prompts = usePrompts()
  const toast = useToast()
  const running = ref(new Set<string>())

  /** The prompt a sign-in to a service waits for a response to: its plugin's that's for no transfer */
  const promptOf = (service: string) => prompts.waiting.find((prompt) => prompt.request.transferId === null && prompt.pluginId === accounts.pluginOf(service))

  /** What to say of an account signed in to: of one of a website, the site */
  const signedInTo = (service: string, account: AccountInfo) =>
    service === websites ? t('accounts.signedInToSite', { site: account.id }) : t('accounts.signedInTo', { service: accounts.titleOf(service), account: account.name })

  /**
   * Signs in to a service, for a link where it's for one; whether the account is there. While one waits for a response to
   * its prompt, which may have been put aside, it opens that again instead.
   */
  async function signIn(service: string, reference: string | null = null): Promise<boolean> {
    const waiting = promptOf(service)
    if (waiting) prompts.show(waiting.id)
    if (waiting || running.value.has(service)) return false
    running.value.add(service)
    try {
      // For the service's name and its plugin
      if (!accounts.loaded) await accounts.load()
      const account = await accounts.signIn(service, reference)
      toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: signedInTo(service, account) })
      return true
    } catch (failure) {
      // The user can take longer on the service's page than a proxy lets a quiet request last: signing in goes on while its
      // prompt waits, and the account is listed once it's there
      if (!wasCutOff(failure) || !promptOf(service)) {
        toast.add({
          color: 'error',
          icon: 'i-lucide-circle-x',
          title: t('accounts.signInFailed', { service: accounts.titleOf(service) }),
          description: messageOf(failure),
        })
      }
      return false
    } finally {
      running.value.delete(service)
    }
  }

  return {
    /** The services being signed in to where there's nothing for the user to do: not while a prompt waits, which signing in opens again */
    signingIn: computed<ReadonlySet<string>>(() => new Set([...running.value].filter((service) => !promptOf(service)))),
    signIn,
    /** The service to sign in to for a transfer that failed for want of an account: its resolver's, a website only for a link to one */
    serviceFor(transfer: TransferInfo | null): string | null {
      const link = transfer && signInLink(transfer)
      if (!link) return null
      const service = transfer.error?.side === 'Target' ? websites : resolvers.serviceOf(transfer.resolver)
      return service === websites && !/^https?:/i.test(link) ? null : service
    },
  }
}
