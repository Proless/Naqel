import { useToast } from '@nuxt/ui/composables'
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { NaqelError, wasCutOff, type JobInfo } from '../api/client'
import { needsSignIn } from '../lib/jobs'
import { useAccounts } from '../stores/accounts'
import { useQuestions } from '../stores/questions'
import { useResolvers } from '../stores/resolvers'

/**
 * Signs in to a service from anywhere in the UI, its plugin's question opening on the page, and says in a toast how it
 * went: from the accounts' page, or for a link or a transfer that needs an account.
 */
export function useSignIn() {
  const accounts = useAccounts()
  const resolvers = useResolvers()
  const questions = useQuestions()
  const toast = useToast()
  const { t } = useI18n()
  const signingIn = ref(new Set<string>())

  /** Signs in to a service, for a link where it's for one; whether the account is there. */
  async function signIn(service: string, reference: string | null = null): Promise<boolean> {
    if (signingIn.value.has(service)) return false
    signingIn.value.add(service)
    try {
      // For the service's name and its plugin
      if (!accounts.loaded) await accounts.load()
      const account = await accounts.signIn(service, reference)
      toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('accounts.signedInTo', { service: accounts.titleOf(service), account: account.name }) })
      return true
    } catch (failure) {
      // The user can take longer on the service's page than a proxy lets a quiet request last: signing in goes on while its
      // question waits, and the account is listed once it's there
      if (!wasCutOff(failure) || !questions.waiting.some((question) => question.request.jobId === null && question.pluginId === accounts.pluginOf(service))) {
        toast.add({
          color: 'error',
          icon: 'i-lucide-circle-x',
          title: t('accounts.signInFailed', { service: accounts.titleOf(service) }),
          description: failure instanceof NaqelError ? failure.message : String(failure),
        })
      }
      return false
    } finally {
      signingIn.value.delete(service)
    }
  }

  return {
    signingIn,
    signIn,
    /** The service to sign in to for a transfer that failed for want of an account: its resolver's plugin's, once the services are listed */
    serviceFor: (job: JobInfo | null): string | null => (job && needsSignIn(job) ? accounts.serviceOf(resolvers.pluginOf(job.resolver)) : null),
  }
}
