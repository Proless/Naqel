import { useToast } from '@nuxt/ui/composables'
import { ref } from 'vue'
import { t } from '../i18n'
import { pickFiles } from '../lib/device-files'
import type { PluginInfo, PluginPackage } from '../lib/plugins'
import { zipOf } from '../lib/zip'
import { messageOf } from '../lib/errors'
import { usePlugins } from '../stores/plugins'
import { useServer } from '../stores/server'

/**
 * Installs or updates a plugin from the catalog, and says how it went: installed, waiting for the next start, or
 * installed but not loaded. The first plugin from someone, and one that takes another's place, is asked about before
 * (`asking`, which `PluginPublisherDialog` shows and answers). The catalog, an installed plugin's update and a plugin the
 * user has as a file or a folder all install through it.
 */
export function usePluginInstall() {
  const plugins = usePlugins()
  const server = useServer()
  const toast = useToast()
  /** The id of the plugin being installed, or null */
  const installing = ref<string | null>(null)
  /** Whether one the user has as a file or a folder is being installed */
  const installingFile = ref(false)

  /** The package the user is asked about, or null */
  const asking = ref<PluginPackage | null>(null)
  let answered: (install: boolean) => void = () => undefined

  function answer(yes: boolean): void {
    asking.value = null
    answered(yes)
  }

  /** Installs a package, once the user agrees where they have nothing from who offers it; true when it's installed and loaded. */
  async function install(found: PluginPackage): Promise<boolean> {
    if (found.newPublisher || found.replacesAnother) {
      answered(false)
      const agreed = new Promise<boolean>((resolve) => (answered = resolve))
      asking.value = found
      if (!(await agreed)) return false
    }
    installing.value = found.id
    try {
      await plugins.install(found.id, found.version, found.source)
      await plugins.load()
      const plugin = plugins.all.find((each) => each.id.toLowerCase() === found.id.toLowerCase())
      return say(found.title, found.version, plugin)
    } catch (failure) {
      toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('plugins.install.failed', { title: found.title }), description: messageOf(failure) })
      return false
    } finally {
      installing.value = null
    }
  }

  // How it went, and whether it's installed and loaded
  function say(title: string, version: string, plugin: PluginInfo | undefined): boolean {
    if (plugin?.status === 'Failed') {
      toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('plugins.install.didntLoad', { title, version }), description: plugin.problem ?? undefined })
      return false
    }
    if (plugin?.status === 'Pending' || plugin?.pendingVersion) {
      toast.add({ color: 'info', icon: 'i-lucide-refresh-cw', title: t(server.access?.desktop ? 'plugins.install.nextNaqel' : 'plugins.install.nextServer', { title, version }) })
      return false
    }
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('plugins.install.done', { title, version }) })
    return true
  }

  /** Has the user choose a plugin's package or its folder, and installs it; true when it's installed and loaded. */
  async function installOwn(folder: boolean): Promise<boolean> {
    const files = await pickFiles(folder, false)
    if (files.length === 0) return false
    installingFile.value = true
    try {
      const plugin = await plugins.installFile(folder ? await zipOf(files.map((file) => ({ path: file.webkitRelativePath || file.name, file }))) : files[0]!)
      await plugins.load()
      return say(plugin.name, plugin.pendingVersion ?? plugin.version, plugin)
    } catch (failure) {
      toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('plugins.own.failed'), description: messageOf(failure) })
      return false
    } finally {
      installingFile.value = false
    }
  }

  return { installing, install, installingFile, installOwn, asking, answer }
}
