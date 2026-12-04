import { defineStore } from 'pinia'
import { ref, shallowRef } from 'vue'
import { connectHost, host, type DesktopOption, type DesktopOptions, type PickedFolder } from '../api/host'

/**
 * The desktop app the page runs in, if it does: picking folders of the computer, the app's own options, and the links
 * another start of Naqel hands over, kept until the downloads take them.
 */
export const useDesktop = defineStore('desktop', () => {
  const available = ref(false)
  const options = ref<DesktopOptions | null>(null)
  /** Links handed over, waiting for New download to open with them. */
  const handedOver = shallowRef<string[] | null>(null)

  return {
    available,
    options,
    handedOver,
    /** Connects to the app, if the page runs in its window. */
    async start(): Promise<void> {
      host.onLinks((links) => {
        handedOver.value = [...(handedOver.value ?? []), ...links]
      })
      available.value = await connectHost()
    },
    pickFolder: (title: string): Promise<PickedFolder | null> => host.pickFolder(title),
    async loadOptions(): Promise<void> {
      options.value = await host.options()
    },
    async setOption(option: DesktopOption, value: boolean): Promise<void> {
      options.value = await host.setOption(option, value)
    },
    /** Takes the links handed over, for New download. */
    takeLinks(): string[] | null {
      const links = handedOver.value
      handedOver.value = null
      return links
    },
  }
})
