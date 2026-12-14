import { useToast } from '@nuxt/ui/composables'
import { ref } from 'vue'
import { NaqelError } from '../api/client'
import { t } from '../i18n'
import type { PluginPackage } from '../lib/plugins'
import { usePlugins } from '../stores/plugins'
import { useServer } from '../stores/server'

/**
 * Installs or updates a plugin from the catalog, and says how it went: installed, waiting for the next start, or
 * installed but not loaded. The catalog and an installed plugin's update both install through it.
 */
export function usePluginInstall() {
  const plugins = usePlugins()
  const server = useServer()
  const toast = useToast()
  /** The id of the plugin being installed, or null */
  const installing = ref<string | null>(null)

  /** Installs a package; true when it's installed and loaded. */
  async function install(found: PluginPackage): Promise<boolean> {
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
      toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('plugins.install.failed', { title: found.title }), description: failure instanceof NaqelError ? failure.message : String(failure) })
      return false
    } finally {
      installing.value = null
    }
  }

  return { installing, install }
}
