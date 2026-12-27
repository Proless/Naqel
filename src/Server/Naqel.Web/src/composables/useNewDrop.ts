import { ref } from 'vue'
import { parseLinks } from '../lib/actions'
import { entriesDropped } from '../lib/device-files'
import { useNewTransfer } from '../stores/new-transfer'

/**
 * Has New take what's pasted into a field of it or dropped on it: links go straight into its list, and so do this device's files
 * and folders. Whether something is held over it now shows in `over`.
 */
export function useNewDrop() {
  const draft = useNewTransfer()
  const over = ref(false)

  return {
    over,
    /** For the field links are typed in; anything without a link is pasted as anywhere */
    onPaste(event: ClipboardEvent): void {
      const pasted = event.clipboardData?.getData('text/plain') ?? ''
      if (parseLinks(pasted).links.length === 0) return
      event.preventDefault()
      draft.start(pasted)
    },
    /** For what things are dropped on */
    dropTarget: {
      dragover(event: DragEvent): void {
        event.preventDefault()
        over.value = true
      },
      dragleave(event: DragEvent): void {
        // Not for each thing on it that's passed
        if (!(event.currentTarget as Element).contains(event.relatedTarget as Node | null)) over.value = false
      },
      drop(event: DragEvent): void {
        event.preventDefault()
        over.value = false
        const dropped = event.dataTransfer
        if (dropped?.files.length) void draft.addFromDevice(entriesDropped(dropped))
        else draft.start(dropped?.getData('text/uri-list') || dropped?.getData('text/plain') || '')
      },
    },
  }
}
