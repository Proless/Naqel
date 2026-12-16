import { useToast } from '@nuxt/ui/composables'
import { ref } from 'vue'
import { NaqelError } from '../api/client'
import { translatePlugin } from '../i18n/plugins'
import type { PluginAction } from '../lib/plugins'
import { usePlugins } from '../stores/plugins'

/**
 * Runs a plugin's action, such as sending a test notification, with the values typed, and says what happened: the
 * plugin's answer, or under the action's title why it failed. The settings page and an entry's dialog both run them.
 */
export function usePluginAction() {
  const plugins = usePlugins()
  const toast = useToast()
  /** The key of the action running, or null */
  const running = ref<string | null>(null)

  /** The action's title in the UI's language. */
  function titleOf(pluginId: string, action: PluginAction): string {
    const key = action.entryKind ? `entryKinds.${action.entryKind}.actions.${action.key}.title` : `actions.${action.key}.title`
    return translatePlugin(pluginId, key, action.title)
  }

  /** The action's description in the UI's language, or undefined. */
  function descriptionOf(pluginId: string, action: PluginAction): string | undefined {
    if (!action.description) return undefined
    const key = action.entryKind ? `entryKinds.${action.entryKind}.actions.${action.key}.description` : `actions.${action.key}.description`
    return translatePlugin(pluginId, key, action.description)
  }

  /** Runs it; for an entry's, with the entry being edited, or null for one not added yet. */
  async function run(pluginId: string, action: PluginAction, values: Record<string, string>, entryId: string | null = null): Promise<void> {
    running.value = action.key
    try {
      const entry = action.entryKind ? { kind: action.entryKind, id: entryId } : undefined
      const message = await plugins.runAction(pluginId, action.key, values, entry)
      toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: message })
    } catch (failure) {
      toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: titleOf(pluginId, action), description: failure instanceof NaqelError ? failure.message : String(failure) })
    } finally {
      running.value = null
    }
  }

  return { running, run, titleOf, descriptionOf }
}
