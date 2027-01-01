import { defineStore } from 'pinia'
import { ref, shallowRef } from 'vue'
import { connectHost, host, type DesktopOption, type DesktopOptions, type PickedFile, type PickedFolder } from '../api/host'

/**
 * The desktop app the page runs in, if it does: picking folders and files of the computer, the app's own options, and the links
 * another start of Naqel hands over, kept until the transfers take them.
 */
export const useDesktop = defineStore('desktop', () => {
  const available = ref(false)
  /** Whether the app has answered, or the wait for it is over. */
  const known = ref(false)
  /** Whether the app opens its own settings from this page, which is then a server's. */
  const settingsInApp = ref(false)
  const options = ref<DesktopOptions | null>(null)
  /** Links handed over, waiting for New to open with them. */
  const handedOver = shallowRef<string[] | null>(null)

  return {
    available,
    known,
    settingsInApp,
    options,
    handedOver,
    /** Connects to the app, if the page runs in its window. */
    async start(): Promise<void> {
      host.onLinks((links) => {
        handedOver.value = [...(handedOver.value ?? []), ...links]
      })
      available.value = await connectHost()
      known.value = true
    },
    /** On a server's page, asks the app, if it runs in its window, whether it opens its own settings from here. */
    async startOnServer(): Promise<void> {
      settingsInApp.value = (await connectHost()) && (await host.offersSettings())
    },
    showSettings: (): Promise<null> => host.showSettings(),
    useOnlyServers: (): Promise<null> => host.useOnlyServers(),
    pickFolder: (title: string): Promise<PickedFolder | null> => host.pickFolder(title),
    pickFiles: (title: string): Promise<PickedFile[]> => host.pickFiles(title),
    async loadOptions(): Promise<void> {
      options.value = await host.options()
    },
    async setOption(option: DesktopOption, value: boolean): Promise<void> {
      options.value = await host.setOption(option, value)
    },
    /** Takes the links handed over, for New. */
    takeLinks(): string[] | null {
      const links = handedOver.value
      handedOver.value = null
      return links
    },
  }
})
