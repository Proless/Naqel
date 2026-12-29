import { useToast } from '@nuxt/ui/composables'
import { ref } from 'vue'
import { t } from '../i18n'
import type { PluginPackage } from '../lib/plugins'
import { messageOf } from '../lib/errors'
import { usePlugins } from '../stores/plugins'
import { useServer } from '../stores/server'

/**
 * Installs or updates a plugin from the catalog, and says how it went: installed, waiting for the next start, or
 * installed but not loaded. The first plugin from someone is asked about before (`asking`, which `PluginPublisherDialog`
 * shows and answers). The catalog and an installed plugin's update both install through it.
 */
export function usePluginInstall() {
  const plugins = usePlugins()
  const server = useServer()
  const toast = useToast()
  /** The id of the plugin being installed, or null */
  const installing = ref<string | null>(null)

  /** The package the user is asked about, or null */
  const asking = ref<PluginPackage | null>(null)
  let answered: (install: boolean) => void = () => undefined

  function answer(yes: boolean): void {
    asking.value = null
    answered(yes)
  }

  /** Installs a package, once the user agrees where they have nothing from who offers it; true when it's installed and loaded. */
  async function install(found: PluginPackage): Promise<boolean> {
    if (found.newPublisher) {
      answered(false)
      const agreed = new Promise<boolean>((resolve) => (answered = resolve))
      asking.value = found
      if (!(await agreed)) return false
    }
    installing.value = found.id
    try {
      await plugins.install(found.id, found.version)
      await plugins.load()
      const plugin = plugins.all.find((each) => each.id.toLowerCase() === found.id.toLowerCase())
      if (plugin?.status === 'Failed') {
        toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('plugins.install.didntLoad', { title: found.title, version: found.version }), description: plugin.problem ?? undefined })
        return false
      }
      if (plugin?.status === 'Pending' || plugin?.pendingVersion) {
        toast.add({ color: 'info', icon: 'i-lucide-refresh-cw', title: t(server.access?.desktop ? 'plugins.install.nextNaqel' : 'plugins.install.nextServer', { title: found.title, version: found.version }) })
        return false
      }
      toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('plugins.install.done', { title: found.title, version: found.version }) })
      return true
    } catch (failure) {
      toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('plugins.install.failed', { title: found.title }), description: messageOf(failure) })
      return false
    } finally {
      installing.value = null
    }
  }

  return { installing, install, asking, answer }
}
